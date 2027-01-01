using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection.Emit;
using HarmonyLib;
using Sandbox.Graphics.GUI;
using VRage;
using VRage.Input;
using Editor = Sandbox.Graphics.GUI.MyGuiControlMultilineEditableText;
using Status = Sandbox.Graphics.GUI.ThrottledKeyStatus;

namespace Arstraea.KoreanPatch.Input
{
    // 한 번의 입력칸 활성화에만 속한다. 게임 스레드가 확정과 종료를 모두
    // 확인한 뒤 원래 위·아래 처리에 한 번만 돌려준다. 임시 글자를 직접 확정하지 않는다.
    //
    // One editor activation owns the request. Return one press to the stock handler
    // after the UI receives both result and end. Never promote a preview to a result.
    internal sealed class MultilineNavigation
    {
        internal const string PatchId = "Arstraea.KoreanPatch.MultilineNavigation";
        private static Func<Editor, int, int> columnAt;
        private static AccessTools.FieldRef<Editor, int> caret, preferredColumn;
        private static readonly long Timeout = Stopwatch.Frequency / 2;
        private static bool installed;

        internal static void Install()
        {
            if (installed) return;
            try
            {
                var column = ProcessorAccess.RequireMethod(typeof(Editor), "GetCarriageColumn", typeof(int), typeof(int));
                columnAt = (Func<Editor, int, int>)Delegate.CreateDelegate(typeof(Func<Editor, int, int>), column);
                caret = AccessTools.FieldRefAccess<Editor, int>("m_carriagePositionIndex");
                preferredColumn = AccessTools.FieldRefAccess<Editor, int>("m_currentCarriageColumn");
                var hooks = new PatchTransaction(PatchId);
                hooks.Add(ProcessorAccess.RequireMethod(typeof(MyGuiControlMultilineText), "HandleInput", typeof(MyGuiControlBase)),
                    transpiler: new HarmonyMethod(typeof(MultilineNavigation), nameof(FilterVerticalKeys)));
                hooks.Apply();
                installed = true;
            }
            catch (Exception error)
            {
                if (error is PatchRollbackException) throw;
                Fonts.PatchStartupGate.WriteLog("Multiline IME navigation unavailable: " + error.Message);
            }
        }

        // 미리보기를 지울 때만 열이 갱신되는 엔진 경로를 보완한다. 줄 이동마다
        // 덮어쓰면 짧은 줄을 거친 뒤 원래의 긴 줄에서 목표 열을 잃는다.
        //
        // Removing a preview updates the column but inserting its result does not.
        // Updating on every move would lose the preferred column across short lines.
        internal static void UpdateColumn(IMyImeActiveControl target)
        {
            if (installed && target is Editor editor)
                preferredColumn(editor) = columnAt(editor, caret(editor));
        }

        // 키 반복 판정 뒤의 두 지점만 보정한다. 줄바꿈 계산, 선택, 스크롤,
        // 방향키 반복 시간은 계속 게임 컨트롤이 처리한다.
        //
        // Adjust only the two throttled vertical key results. Keep the game's line
        // mapping, selection, scrolling and key repeat timing.
        private static IEnumerable<CodeInstruction> FilterVerticalKeys(IEnumerable<CodeInstruction> instructions)
        {
            var status = AccessTools.DeclaredMethod(typeof(MyKeyThrottler), "GetKeyStatus", new[] { typeof(MyKeys) });
            var filter = AccessTools.DeclaredMethod(typeof(MultilineNavigation), nameof(Filter));
            int up = 0, down = 0;
            CodeInstruction previous = null;
            foreach (var code in instructions)
            {
                yield return code;
                if (previous != null && code.Calls(status)
                    && (previous.LoadsConstant((int)MyKeys.Up) || previous.LoadsConstant((int)MyKeys.Down)))
                {
                    bool isUp = previous.LoadsConstant((int)MyKeys.Up);
                    if (isUp) up++; else down++;
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Ldc_I4, (int)(isUp ? MyKeys.Up : MyKeys.Down));
                    yield return new CodeInstruction(OpCodes.Call, filter);
                }
                previous = code;
            }
            if (up != 1 || down != 1) throw new InvalidOperationException("Unexpected multiline arrow handlers.");
        }

        private sealed class Move
        {
            internal MyKeys Key;
            internal long Time;
            internal int Epoch;
        }

        private volatile ImeReceiver receiver;
        private volatile Move pending;
        private bool composing, committed;
        private long awaitingResultUntil;

        internal void Attach(ImeReceiver control) => receiver = control;

        internal void Reset()
        {
            pending = null;
            composing = committed = false;
            awaitingResultUntil = 0;
        }

        internal void Applied(bool result, bool preview)
        {
            if (preview || !result) Reset();
            composing = preview;
            committed = result && !preview;
            awaitingResultUntil = 0;
        }

        internal void Ended(bool removedPreview)
        {
            composing = false;
            if (removedPreview)
            {
                committed = false;
                awaitingResultUntil = Stopwatch.GetTimestamp() + Timeout;
            }
        }

        private static Status Filter(Status status, MyGuiControlMultilineText control, MyKeys key)
        {
            if (!(control is Editor editor)) return status;
            var state = ImeControlPolicy.NavigationFor(editor);
            if (state == null || (state.pending == null && status != Status.PRESSED_AND_READY)) return status;
            var input = MyInput.Static;
            if (input.IsAnyShiftKeyPressed() || input.IsAnyCtrlKeyPressed() || input.IsAnyAltKeyPressed()
                || input.IsNewKeyPressed(MyKeys.Escape) || input.IsNewLeftMousePressed())
            {
                state.pending = null;
                return status;
            }
            return state.Poll(status, key, editor.IsImeActive, Stopwatch.GetTimestamp());
        }

        internal Status Poll(Status status, MyKeys key, bool active, long now)
        {
            var window = receiver;
            var move = pending;
            if (window == null || window.ChoosingCandidate ||
                (move != null && (window.NavigationEpoch != move.Epoch || now - move.Time >= Timeout)))
            {
                pending = null;
                return status;
            }
            if (move != null)
            {
                if (move.Key != key)
                {
                    if (status == Status.PRESSED_AND_READY) pending = null;
                    return status;
                }
                if (committed && !active)
                {
                    Reset();
                    return Status.PRESSED_AND_READY;
                }
                return status == Status.UNPRESSED ? status : Status.PRESSED_AND_WAITING;
            }

            bool waiting = active ? composing || committed : now < awaitingResultUntil;
            if (status != Status.PRESSED_AND_READY || !waiting) return status;
            move = new Move { Key = key, Time = now, Epoch = window.NavigationEpoch };
            pending = move;
            if (composing) RequestCompletion(window, move);
            return Status.PRESSED_AND_WAITING;
        }

        private void RequestCompletion(ImeReceiver window, Move move)
        {
            // 창 스레드를 기다리지 않는다. Windows가 이미 확정을 보낸 경우에도
            // 실제 편집 결과는 ProcessorAccess의 UI 큐에서만 판정한다.
            //
            // Do not block the UI on the window thread. Even if Windows already
            // sent a result, only ProcessorAccess's UI queue can confirm the edit.
            int revision = window.CompositionRevision;
            try
            {
                window.BeginInvoke((Action)(() =>
                {
                    if (pending != move || ImeControlPolicy.Navigation != this || !window.Focused
                        || window.NavigationEpoch != move.Epoch || window.ChoosingCandidate
                        || window.CompositionRevision != revision
                        || Stopwatch.GetTimestamp() - move.Time >= Timeout) return;
                    bool requested = NativeIme.CompleteComposition(window.Handle);
                    if (ImeDiagnostics.WantsDetail)
                        ImeDiagnostics.Record("multiline-completion", metadata: "requested=" + requested);
                }));
            }
            catch (InvalidOperationException) { pending = null; } // Receiver closed during dispatch.
        }
    }
}
