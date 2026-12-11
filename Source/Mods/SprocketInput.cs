using System;
using System.Reflection;
using System.Text;
using Arstraea.KoreanPatch.Input;
using HarmonyLib;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage;
using VRage.Input;
using VRage.Utils;
using VRageMath;
using IMyInput = VRage.ModAPI.IMyInput;

namespace Arstraea.KoreanPatch.Mods
{
    // Lumel은 게임 공용 문자 버퍼를 읽는다. 게임의 IME가 숨은 창으로 문자를
    // 받을 때는 포커스된 Sprocket 편집칸에만 기존 Workspace.Text 경로로 전달한다.
    //
    // Lumel reads the game's shared character buffer. When the hidden IME window
    // owns text input, deliver it through Workspace.Text to the focused Sprocket editor.
    internal static class SprocketInput
    {
        private const ulong WorkshopId = 3841033860;
        private const string PatchId = "Arstraea.KoreanPatch.SprocketInput";
        private static Harmony runtime;
        private static Type editableText, tokenBox;
        private static PropertyInfo input, focused, readOnly, tokenReadOnly;
        private static MethodInfo text;
        private static MyModScreen dispatchScreen;
        private static Edit active;
        internal static string Status { get; private set; }

        internal static void Install()
        {
            try
            {
                var hooks = new PatchTransaction(PatchId);
                hooks.Add(AccessTools.Method(typeof(MyScriptManager), "AddAssembly"), prefix: Hook(nameof(AssemblyAdded)));
                hooks.Add(ProcessorAccess.RequireMethod(typeof(MyScriptManager), "LoadData", typeof(void)), prefix: Hook(nameof(Reset)));
                hooks.Add(ProcessorAccess.RequireMethod(typeof(MyScriptManager), "UnloadData", typeof(void)), prefix: Hook(nameof(Reset)));
                hooks.Apply();
            }
            catch (Exception error) { Report("input initialization failed; error=" + error.Message); }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(SprocketInput), name);

        private static void AssemblyAdded(object __0, Assembly __2)
        {
            if (__2 == null || runtime != null || !ImeBootstrap.CompositionHookInstalled) return;
            try
            {
                if (TextHudFontSupport.SteamId(__0) != WorkshopId) return;
                var screen = __2.GetType("Lumel.Screens.GameScreen", true);
                var workspace = __2.GetType("Lumel.Screens.Workspace", true);
                var feed = __2.GetType("Lumel.Screens.KeyFeed", true);
                var keyboard = __2.GetType("Lumel.Input.IKeyboard", true);
                var inputRoot = __2.GetType("Lumel.Input.InputRoot", true);
                var element = __2.GetType("Lumel.Element", true);
                editableText = __2.GetType("Lumel.Text.IEditableText", true);
                tokenBox = __2.GetType("Lumel.Text.TokenBox", true);
                input = RequireProperty(workspace, "Input", inputRoot);
                focused = RequireProperty(inputRoot, "Focused", element);
                readOnly = RequireProperty(editableText, "IsReadOnly", typeof(bool));
                tokenReadOnly = RequireProperty(tokenBox, "IsReadOnly", typeof(bool));
                text = ProcessorAccess.RequireMethod(workspace, "Text", typeof(void), typeof(char));
                if (!typeof(MyModScreen).IsAssignableFrom(screen))
                    throw new InvalidOperationException("Unexpected Lumel screen type.");

                var hooks = new PatchTransaction(PatchId + ".World");
                hooks.Add(ProcessorAccess.RequireMethod(screen, "Dispatch", typeof(void), typeof(IMyInput)),
                    prefix: Hook(nameof(BeginDispatch)), finalizer: Hook(nameof(EndDispatch)));
                hooks.Add(ProcessorAccess.RequireMethod(feed, "Dispatch", typeof(bool), keyboard, workspace, typeof(int)),
                    prefix: Hook(nameof(BindEditor)));
                hooks.Add(ProcessorAccess.RequireMethod(workspace, "Key", typeof(bool), typeof(MyKeys), typeof(bool), typeof(bool)),
                    prefix: Hook(nameof(KeepCompositionKeys)));
                hooks.Add(ProcessorAccess.RequireMethod(screen, "OnClosed", typeof(void), typeof(bool)),
                    prefix: Hook(nameof(CloseScreen)));
                runtime = hooks.Apply();
                Report("input connected.");
            }
            catch (Exception error) { Report("input connection failed; error=" + error.Message); }
        }

        private static PropertyInfo RequireProperty(Type type, string name, Type result)
        {
            PropertyInfo property = type.GetProperty(name);
            if (property?.PropertyType != result || property.GetMethod?.IsStatic != false)
                throw new MissingMemberException(type.FullName, name);
            return property;
        }

        private static void BeginDispatch(MyModScreen __instance, out MyModScreen __state)
        {
            __state = dispatchScreen;
            dispatchScreen = __instance;
        }

        private static void EndDispatch(MyModScreen __state)
        {
            if (active?.Screen == dispatchScreen) active?.TextTarget.EndInputFrame();
            dispatchScreen = __state;
        }

        private static void BindEditor(object __1)
        {
            var screen = dispatchScreen;
            if (screen == null || !screen.HasFocus) return;
            var element = GetFocused(__1);
            if (!IsEditable(element)) element = null;
            if (active == null || active.Screen != screen || !ReferenceEquals(active.Element, element))
            {
                ReleaseEditor();
                if (element == null) return;
                active = new Edit(screen, __1, element);
            }
            ImeBootstrap.TryConnectModEditor(active.TextTarget);
            active.TextTarget.Flush();
        }

        private static object GetFocused(object workspace) => focused.GetValue(input.GetValue(workspace));

        private static bool IsEditable(object element)
        {
            if (element == null) return false;
            if (editableText.IsInstanceOfType(element)) return !(bool)readOnly.GetValue(element);
            return tokenBox.IsInstanceOfType(element) && !(bool)tokenReadOnly.GetValue(element);
        }

        private static bool KeepCompositionKeys(object __instance, MyKeys __0, ref bool __result)
        {
            Edit edit = active;
            if (__0 != MyKeys.Back && __0 != MyKeys.Delete && __0 != MyKeys.Enter && __0 != MyKeys.Escape) return true;
            if (edit == null || !ReferenceEquals(edit.Workspace, __instance) || !edit.TextTarget.HandlesCompositionKeys
                || !edit.IsCurrent()) return true;
            __result = true;
            return false;
        }

        internal static void UpdateFocus()
        {
            if (active != null && !active.IsCurrent()) ReleaseEditor();
        }

        private static void CloseScreen(MyModScreen __instance)
        {
            if (active?.Screen == __instance) ReleaseEditor();
        }

        private static void ReleaseEditor()
        {
            Edit edit = active;
            active = null;
            if (edit != null) ImeBootstrap.DisconnectModEditor(edit.TextTarget);
        }

        private static void Reset()
        {
            ReleaseEditor();
            runtime?.UnpatchAll(runtime.Id);
            runtime = null;
            dispatchScreen = null;
            editableText = tokenBox = null;
            input = focused = readOnly = tokenReadOnly = null;
            text = null;
            Status = null;
        }

        private static void Report(string state)
        {
            Status = DiagnosticText.ModSupport("Sprocket Automation", WorkshopId, state);
            MyLog.Default?.WriteLine("[Arstraea.KoreanPatch] " + Status);
        }

        private sealed class Edit
        {
            internal readonly MyModScreen Screen;
            internal readonly object Workspace, Element;
            internal readonly CommittedTextTarget TextTarget;

            internal Edit(MyModScreen screen, object workspace, object element)
            {
                Screen = screen;
                Workspace = workspace;
                Element = element;
                var write = (Action<char>)Delegate.CreateDelegate(typeof(Action<char>), workspace, text);
                TextTarget = new CommittedTextTarget(IsCurrent, write);
            }

            internal bool IsCurrent() => ReferenceEquals(active, this) && Screen.HasFocus
                && ReferenceEquals(GetFocused(Workspace), Element) && IsEditable(Element);
        }

        // Lumel의 편집 값에는 확정된 글자만 넣는다. 임시 조합을 쓰고 지우면
        // 변경 콜백·검증·실행 취소 내역에도 그 글자가 남을 수 있다.
        //
        // Only committed characters enter Lumel's value. Inserting and undoing
        // provisional text would affect edit callbacks, validation and undo history.
        internal sealed class CommittedTextTarget : IMyImeActiveControl
        {
            private readonly Func<bool> isCurrent;
            private readonly Action<char> write;
            private readonly StringBuilder pending = new StringBuilder();
            private const int PendingLimit = 4096;
            private bool composing, ended;

            internal CommittedTextTarget(Func<bool> isCurrent, Action<char> write)
            {
                this.isCurrent = isCurrent;
                this.write = write;
            }

            public bool IsImeActive
            {
                get => composing;
                set
                {
                    ended |= composing && !value;
                    composing = value;
                }
            }

            internal bool HandlesCompositionKeys => composing || ended;
            internal void EndInputFrame() { ended = false; }
            public void DeactivateIme() { IsImeActive = false; }
            public void InsertChar(bool end, char value)
            {
                if (end && !char.IsControl(value) && pending.Length < PendingLimit) pending.Append(value);
            }
            public void InsertCharMultiple(bool end, string value)
            {
                if (end)
                    foreach (char character in value) InsertChar(true, character);
            }

            // 모드 자체의 입력 콜백 안에서 전달한다. 입력으로 창이 닫히거나
            // 포커스가 바뀌면 남은 글자가 다른 편집칸에 들어가지 않게 한다.
            //
            // Deliver inside the mod's own input callback. Stop if a text edit
            // closes the window or shifts focus before the rest of the batch is sent.
            internal void Flush()
            {
                if (pending.Length == 0) return;
                string committed = pending.ToString();
                pending.Clear();
                foreach (char character in committed)
                {
                    if (!isCurrent()) break;
                    write(character);
                }
            }

            // Lumel handles editing commands and length limits itself.
            public void KeypressBackspace(bool end) { }
            public void KeypressBackspaceMultiple(bool end, int count) { }
            public void KeypressDelete(bool end) { }
            public void KeypressEnter(bool end) { }
            public void KeypressRedo() { }
            public void KeypressUndo() { }
            public int GetMaxLength() => int.MaxValue;
            public int GetSelectionLength() => 0;
            public int GetTextLength() => 0;
            public Vector2 GetCornerPosition() => Vector2.Zero;
            public Vector2 GetCarriagePosition(int shift) => Vector2.Zero;
        }
    }
}
