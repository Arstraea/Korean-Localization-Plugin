using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Arstraea.KoreanPatch.Input;
using HarmonyLib;
using Sandbox.Game.GameSystems.Chat;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;

namespace Arstraea.KoreanPatch.Gui
{
    internal static class ChatCommandAliases
    {
        internal const string PatchId = "Arstraea.KoreanPatch.ChatCommandAliases";
        private static readonly char[] separators = { ' ', '\r', '\n' };

        internal static void Install()
        {
            try
            {
                Type chat = typeof(MySession).Assembly.GetType("Sandbox.Game.Gui.MyGuiScreenChat", true);
                var hooks = new PatchTransaction(PatchId);
                hooks.Add(ProcessorAccess.RequireMethod(chat, "OnInputFieldActivated", typeof(void), typeof(MyGuiControlTextbox)),
                    transpiler: new HarmonyMethod(typeof(ChatCommandAliases), nameof(UseAliasesOnSubmit)));
                hooks.Add(ProcessorAccess.RequireMethod(chat, "TestNamefillPrefixse", typeof(bool), typeof(string),
                        typeof(string).MakeByRefType(), typeof(string).MakeByRefType()),
                    prefix: new HarmonyMethod(typeof(ChatCommandAliases), nameof(UseWhisperAliasForNamefill)));
                hooks.Apply();
            }
            catch (Exception error)
            {
                Fonts.PatchStartupGate.WriteLog("Chat command aliases unavailable: " + error.Message);
            }
        }

        private static IEnumerable<CodeInstruction> UseAliasesOnSubmit(IEnumerable<CodeInstruction> instructions)
        {
            var getText = AccessTools.PropertyGetter(typeof(MyGuiControlTextbox), nameof(MyGuiControlTextbox.Text));
            var read = AccessTools.Method(typeof(ChatCommandAliases), nameof(ReadCommandText));
            var code = new List<CodeInstruction>(instructions);
            int replaced = 0;
            foreach (var instruction in code)
            {
                if (!instruction.Calls(getText)) continue;
                instruction.opcode = OpCodes.Call;
                instruction.operand = read;
                replaced++;
            }
            if (replaced != 1) throw new InvalidOperationException("Unexpected chat submit text getter count.");
            return code;
        }

        private static string ReadCommandText(MyGuiControlTextbox box) =>
            // 게임은 모드의 채팅 차단 이벤트보다 기본 명령을 먼저 검사한다. Build
            // Vision이 채팅을 사용 중이면 별칭으로 인해 채널 전환·전송이 발생하면 안 된다.
            //
            // Built-in commands run before the mod chat interception event. An alias
            // must not send a message or change channels while Build Vision owns chat.
            Normalize(box.Text, MySession.Static?.ChatSystem?.CommandSystem, Mods.BuildVisionInput.BlocksChat);

        private static void UseWhisperAliasForNamefill(ref string __0)
        {
            if (__0?.StartsWith("/ㅈ ", StringComparison.Ordinal) == true && !Mods.BuildVisionInput.BlocksChat)
                __0 = "/w" + __0.Substring(2);
        }

        internal static string Normalize(string text, MyChatCommandSystem commands, bool chatBlocked)
        {
            if (chatBlocked) return text;
            string command = FindCommand(text, out int tokenLength);
            return command != null && commands?.ChatCommands.ContainsKey(command) == true
                ? command + text.Substring(tokenLength) : text;
        }

        private static string FindCommand(string text, out int tokenLength)
        {
            tokenLength = 0;
            if (string.IsNullOrEmpty(text) || text[0] != '/') return null;
            tokenLength = text.IndexOfAny(separators);
            if (tokenLength < 0) tokenLength = text.Length;
            if (tokenLength != 2) return null;
            switch (text[1])
            {
                case 'ㄹ': return "/f";
                case 'ㅎ': return "/g";
                case 'ㅈ': return "/w";
                case '헨': return "/gps";
                default: return null;
            }
        }
    }
}
