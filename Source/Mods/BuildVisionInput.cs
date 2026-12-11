using System;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Arstraea.KoreanPatch.Input;
using HarmonyLib;
using Sandbox.Game.World;
using VRage;
using VRage.Utils;

namespace Arstraea.KoreanPatch.Mods
{
    // Build Vision은 채팅창과 다른 입력칸에서 공용 문자 버퍼를 읽는다.
    // IME 수신부에 온 문자는 해당 모드가 연 편집칸에만 전달해 채팅에 중복 삽입하지 않는다.
    //
    // Build Vision edits a separate field using the shared character buffer.
    // Forward receiver characters only to its open editor to avoid doubling chat input.
    internal static class BuildVisionInput
    {
        private const ulong WorkshopId = 1697184408;
        private const string PatchId = "Arstraea.KoreanPatch.BuildVisionInput";
        private const int BufferLimit = 4096;
        private static Harmony runtime;
        private static Func<bool> menuOpen;
        private static FieldInfo appendAction, charFilter;
        private static volatile Edit active;

        private sealed class Edit
        {
            internal readonly object Box;
            internal InputContext Chat;
            internal readonly Action<char> Append;
            internal readonly Func<char, bool> Filter;
            internal readonly StringBuilder Pending = new StringBuilder();
            internal string Composition, FilteredComposition, Preview;

            internal Edit(object box, InputContext chat, Action<char> append, Func<char, bool> filter)
            {
                Box = box;
                Chat = chat;
                Append = append;
                Filter = filter;
            }
        }

        internal static void Install()
        {
            try
            {
                var hooks = new PatchTransaction(PatchId);
                hooks.Add(AccessTools.Method(typeof(MyScriptManager), "AddAssembly"), prefix: Hook(nameof(AssemblyAdded)));
                hooks.Add(AccessTools.Method(typeof(MyScriptManager), "LoadData"), prefix: Hook(nameof(Reset)));
                hooks.Add(AccessTools.Method(typeof(MyScriptManager), "UnloadData"), postfix: Hook(nameof(Reset)));
                hooks.Apply();
            }
            catch (Exception error) { Report("input initialization failed; error=" + error.Message); }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(BuildVisionInput), name);

        private static void AssemblyAdded(object __0, Assembly __2)
        {
            if (__2 == null || runtime != null) return;
            try
            {
                if (TextHudFontSupport.SteamId(__0) != WorkshopId) return;
                var hud = __2.GetType("DarkHelmet.BuildVision2.QuickActionHudSpace");
                var isOpen = hud == null ? null : AccessTools.DeclaredPropertyGetter(hud, "Open");
                if (isOpen?.IsStatic == true && isOpen.ReturnType == typeof(bool))
                    menuOpen = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), isOpen);
                if (!ImeBootstrap.CompositionHookInstalled) return;
                Type box = __2.GetType("RichHudFramework.UI.TextBox", true);
                Type input = __2.GetType("RichHudFramework.UI.TextInput", true);
                Type binds = __2.GetType("RichHudFramework.UI.Client.BindManager", true);
                if (AccessTools.Field(box, "textInput")?.FieldType != input)
                    throw new MissingFieldException(box.FullName, "textInput");
                appendAction = AccessTools.Field(input, "AppendAction");
                charFilter = AccessTools.Field(input, "IsCharAllowedFunc");
                if (appendAction?.FieldType != typeof(Action<char>) || charFilter?.FieldType != typeof(Func<char, bool>))
                    throw new MissingMemberException(input.FullName, "text input callbacks");
                MethodInfo chatState = AccessTools.DeclaredPropertyGetter(binds, "IsChatOpen");
                if (chatState == null || !chatState.IsStatic || chatState.ReturnType != typeof(bool))
                    throw new MissingMemberException(binds.FullName, "IsChatOpen");

                var hooks = new PatchTransaction(PatchId + ".World");
                hooks.Add(ProcessorAccess.RequireMethod(box, "OpenInput", typeof(void)), postfix: Hook(nameof(OpenInput)));
                hooks.Add(ProcessorAccess.RequireMethod(box, "CloseInput", typeof(void)), prefix: Hook(nameof(CloseInput)));
                hooks.Add(ProcessorAccess.RequireMethod(box, "RemoveLastChar", typeof(void)), prefix: Hook(nameof(Backspace)));
                hooks.Add(chatState, postfix: Hook(nameof(ChatState)));
                runtime = hooks.Apply();
                Report("input connected.");
                BuildVisionCompositionPreview.Install(__2, box);
            }
            catch (Exception error) { Report("input connection failed; error=" + error.Message); }
        }

        private static void OpenInput(object __instance, object ___textInput)
        {
            if (___textInput == null) return;
            var append = (Action<char>)appendAction.GetValue(___textInput);
            if (append != null)
                active = new Edit(__instance, ImeControlPolicy.CurrentChat, append,
                    (Func<char, bool>)charFilter.GetValue(___textInput));
        }

        private static void CloseInput(object __instance)
        {
            if (!ReferenceEquals(active?.Box, __instance)) return;
            active = null;
            BuildVisionCompositionPreview.Clear();
        }

        internal static void Accept(char value)
        {
            Edit edit = active;
            if (!char.IsControl(value) && IsCurrent(edit))
                lock (edit.Pending)
                    if (edit.Pending.Length < BufferLimit) edit.Pending.Append(value);
        }

        internal static void Compose(string committed, string composition)
        {
            Edit edit = active;
            if (!IsCurrent(edit)) return;
            lock (edit.Pending)
            {
                if (committed != null)
                    foreach (char value in committed)
                    {
                        if (edit.Pending.Length == BufferLimit) break;
                        if (!char.IsControl(value)) edit.Pending.Append(value);
                    }
                edit.Composition = composition?.Length > BufferLimit
                    ? composition.Substring(0, BufferLimit) : composition;
            }
        }

        internal static bool TryGetPreview(out object box, out string text)
        {
            Edit edit = active;
            box = edit?.Box;
            text = edit?.Preview;
            return !string.IsNullOrEmpty(text) && IsCurrent(edit);
        }

        internal static bool BlocksChat => menuOpen?.Invoke() == true || IsCurrent(active);

        private static void UpdatePreview(Edit edit, string composition)
        {
            if (edit.FilteredComposition == composition) return;
            edit.FilteredComposition = composition;
            edit.Preview = string.IsNullOrEmpty(composition) ? null
                : new string(composition.Where(value => !char.IsControl(value)
                    && (edit.Filter == null || edit.Filter(value))).ToArray());
        }

        private static bool IsCurrent(Edit edit)
        {
            InputContext chat = ImeControlPolicy.CurrentChat;
            if (edit == null || chat == null) return false;
            // 모드가 채팅 단축키를 실제 채팅창의 포커스보다 먼저 읽을 수 있다.
            //
            // Build Vision may see the chat key before the game gives the chat box focus.
            InputContext bound = Volatile.Read(ref edit.Chat) ?? Interlocked.CompareExchange(ref edit.Chat, chat, null) ?? chat;
            object target = bound.Target.Target;
            return target != null && ReferenceEquals(target, chat.Target.Target);
        }

        private static bool Backspace(object __instance)
        {
            Edit edit = active;
            return !ReferenceEquals(edit?.Box, __instance) || !IsCurrent(edit)
                || !(edit.Chat.Target.Target is IMyImeActiveControl control && control.IsImeActive);
        }

        private static void ChatState(ref bool __result)
        {
            Edit edit = active;
            if (edit == null) return;

            // 모드가 Enter로 이름을 적용하기 전에 이번 입력을 비운다. 첫 Enter가
            // 조합만 끝낸 경우 실제 채팅창은 열린 상태이므로 편집을 계속한다.
            //
            // Drain before Build Vision reads the field on Enter. Keep editing while
            // the real chat is still open after an Enter that only ends composition.
            string text, composition;
            lock (edit.Pending)
            {
                text = edit.Pending.Length == 0 ? null : edit.Pending.ToString();
                if (text != null) edit.Pending.Clear();
                composition = edit.Composition;
            }
            if (text != null)
                foreach (char value in text)
                    if (edit.Filter == null || edit.Filter(value)) edit.Append(value);
            bool chatOpen = IsCurrent(edit) && edit.Chat.Screen.Target is IVRageGuiScreen screen && screen.IsOpened;
            UpdatePreview(edit, chatOpen ? composition : null);
            if (chatOpen) __result = true;
        }

        private static void Reset()
        {
            active = null;
            menuOpen = null;
            BuildVisionCompositionPreview.Reset();
            runtime?.UnpatchAll(runtime.Id);
            runtime = null;
            appendAction = charFilter = null;
        }

        internal static void Report(string state) =>
            MyLog.Default?.WriteLine("[Arstraea.KoreanPatch] " + DiagnosticText.ModSupport("Build Vision", WorkshopId, state));
    }
}
