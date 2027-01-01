using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml.Serialization;
using Arstraea.KoreanPatch.Localization;
using Sandbox.Graphics.GUI;
using VRage.Utils;

namespace Arstraea.KoreanPatch.Gui
{
    internal static class PulsarRestart
    {
        // 프로필 편집 중에는 아직 Apply하지 않은 변경을 버리지 않는다. 두 로더 버전의
        // 프로필 스키마가 다르므로 로더의 저장 형식으로 메모리에서만 비교한다.
        //
        // Don't discard unapplied changes in the underlying Pulsar menu. Its profile schema
        // varies by version, so compare the loader's serialized profiles in memory only.
        internal static bool HasPendingChanges(object menu)
        {
            var type = menu.GetType();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var draft = type.GetField("draft", fields)?.GetValue(menu);
            var profiles = type.GetField("profiles", fields)?.GetValue(menu);
            var current = profiles?.GetType().GetProperty("Current")?.GetValue(profiles);
            if (draft == null || current == null || current.GetType() != draft.GetType())
                throw new InvalidOperationException("Pulsar profile state unavailable.");
            var serializer = new XmlSerializer(draft.GetType());
            string Snapshot(object profile)
            {
                using (var writer = new StringWriter())
                {
                    serializer.Serialize(writer, profile);
                    return writer.ToString();
                }
            }
            return Snapshot(draft) != Snapshot(current);
        }

        internal static Action Resolve(Assembly loader)
        {
            // 2.5에서 LoaderTools가 internal로 바뀌었다. 월드 저장 확인과 재실행 인수는
            // 계속 로더에 맡기며 이 진입점이 없어도 직접 프로세스를 종료하지 않는다.
            //
            // LoaderTools became internal in 2.5. Leave world saves and launch arguments to
            // Pulsar and never terminate the process ourselves if its entry point changes.
            var method = loader?.GetType("Pulsar.Legacy.Loader.LoaderTools")?.GetMethod("AskToRestart",
                BindingFlags.Static | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException("Pulsar.Legacy.Loader.LoaderTools", "AskToRestart");
            return (Action)Delegate.CreateDelegate(typeof(Action), method);
        }

        internal static void Request()
        {
            try
            {
                foreach (var screen in MyScreenManager.Screens)
                {
                    if (screen.GetType().FullName == "Pulsar.Legacy.Screens.MainPluginMenu" && HasPendingChanges(screen))
                    {
                        Notice(KoreanText.RestartPendingProfile);
                        return;
                    }
                }
                Resolve(Assembly.GetEntryAssembly())();
            }
            catch (Exception error) { Unavailable(error); }
        }

        internal static void Unavailable(Exception error)
        {
            MyLog.Default.WriteLine("[Arstraea.KoreanPatch] Restart unavailable: " + error);
            Notice(KoreanText.RestartUnavailable);
        }

        private static void Notice(string message) =>
            MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(messageCaption: new StringBuilder(KoreanText.RestartTitle),
                messageText: new StringBuilder(message)));
    }
}
