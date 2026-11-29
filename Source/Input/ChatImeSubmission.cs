using System;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using VRage;

namespace Arstraea.KoreanPatch.Input
{
    // 채팅 Enter를 실제 입력칸의 조합 상태에 연결한다. Windows는 확정과 종료를
    // 어느 순서로든 전달할 수 있으므로 조합 종료만으로 전송하지 않는다.
    //
    // Tie the chat Enter to the actual editor's composition. Windows may deliver
    // result and end in either order; an end notification alone cannot submit.
    internal static class ChatImeSubmission
    {
        internal const string PatchId = "Arstraea.KoreanPatch.ChatImeSubmission";
        private static readonly ConditionalWeakTable<MyGuiControlTextbox, Submission> submissions =
            new ConditionalWeakTable<MyGuiControlTextbox, Submission>();
        private static Func<bool> enterPressed, escapePressed;
        private static bool installed;

        internal enum Decision { Normal, Wait, Submit }

        internal sealed class Submission
        {
            // The bound only abandons incomplete work; a valid result is never delayed.
            private static readonly long ExpiryTicks = Stopwatch.Frequency / 2;
            private bool committed, awaitingResult, requested;
            private long endedAt, requestedAt;

            internal void Applied(bool committedText, bool composingText)
            {
                if (composingText || !committedText) Reset();
                else
                {
                    committed = true;
                    awaitingResult = false;
                }
            }

            internal void Ended(bool removedProvisional, long now)
            {
                if (!removedProvisional) return;
                committed = false;
                awaitingResult = true;
                endedAt = now;
            }

            internal Decision Poll(bool enter, bool imeActive, long now)
            {
                if (awaitingResult && now - endedAt >= ExpiryTicks) awaitingResult = false;
                if (requested && now - requestedAt >= ExpiryTicks) requested = false;
                if (committed && (requested || (enter && imeActive)))
                {
                    Reset();
                    return Decision.Submit;
                }
                if (!enter || (!imeActive && !awaitingResult)) return Decision.Normal;
                if (!requested)
                {
                    requested = true;
                    requestedAt = now;
                }
                return Decision.Wait;
            }

            internal void Reset() { committed = awaitingResult = requested = false; }
        }

        internal static void Install()
        {
            if (installed) return;
            try
            {
                Type chat = typeof(MySession).Assembly.GetType("Sandbox.Game.Gui.MyGuiScreenChat", true);
                if (AccessTools.Field(chat, "m_chatTextbox")?.FieldType != typeof(MyGuiControlTextbox))
                    throw new MissingFieldException(chat.FullName, "m_chatTextbox");
                var input = Assembly.Load("VRage.Input").GetType("VRage.Input.MyInput", true);
                MethodInfo getInput = AccessTools.PropertyGetter(input, "Static");
                MethodInfo newKey = getInput?.ReturnType.GetMethod("IsNewKeyPressed");
                if (newKey == null || newKey.ReturnType != typeof(bool))
                    throw new MissingMethodException(input.FullName, "IsNewKeyPressed");
                enterPressed = KeyReader(getInput, newKey, "Enter");
                escapePressed = KeyReader(getInput, newKey, "Escape");
                var hooks = new PatchTransaction(PatchId);
                hooks.Add(ProcessorAccess.RequireMethod(chat, "HandleInput", typeof(void), typeof(bool)),
                    prefix: new HarmonyMethod(typeof(ChatImeSubmission), nameof(HandleInput)));
                hooks.Apply();
                installed = true;
            }
            catch (Exception error)
            {
                Fonts.PatchStartupGate.WriteLog("Chat IME submission unavailable: " + error.Message);
            }
        }

        private static Func<bool> KeyReader(MethodInfo getInput, MethodInfo newKey, string name)
        {
            object key = Enum.Parse(newKey.GetParameters()[0].ParameterType, name);
            return Expression.Lambda<Func<bool>>(Expression.Call(Expression.Call(getInput), newKey,
                Expression.Constant(key))).Compile();
        }

        // Only the UI thread observes composition edits or consumes a queued Enter.
        private static Submission StateFor(IMyImeActiveControl target)
        {
            return installed && target is MyGuiControlTextbox box
                && ReferenceEquals(ImeControlPolicy.CurrentChat?.Target.Target, box)
                ? submissions.GetOrCreateValue(box) : null;
        }

        internal static void Begin(IMyImeActiveControl target) => StateFor(target)?.Reset();

        internal static void Applied(IMyImeActiveControl target, bool committed, bool composing) =>
            StateFor(target)?.Applied(committed, composing);

        internal static void Ended(IMyImeActiveControl target, bool removedProvisional) =>
            StateFor(target)?.Ended(removedProvisional, Stopwatch.GetTimestamp());

        internal static void Forget(object target)
        {
            if (target is MyGuiControlTextbox box) submissions.Remove(box);
        }

        private static bool HandleInput(IVRageGuiScreen __instance, MyGuiControlTextbox ___m_chatTextbox)
        {
            MyGuiControlTextbox box = ___m_chatTextbox;
            InputContext chat = ImeControlPolicy.CurrentChat;
            if (box == null || !submissions.TryGetValue(box, out Submission state)) return true;
            if (!__instance.IsOpened || !box.HasFocus || !ReferenceEquals(chat?.Screen.Target, __instance)
                || !ReferenceEquals(chat.Target.Target, box) || Mods.BuildVisionInput.BlocksChat || escapePressed())
            {
                state.Reset();
                return true;
            }
            Decision decision = state.Poll(enterPressed(), box.IsImeActive, Stopwatch.GetTimestamp());
            if (decision == Decision.Submit) box.KeypressEnter(true);
            return decision == Decision.Normal;
        }
    }
}
