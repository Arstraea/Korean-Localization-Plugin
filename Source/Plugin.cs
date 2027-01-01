using Arstraea.KoreanPatch.Localization;
using System;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp;
using VRage.Scripting;
using System.Runtime.CompilerServices;
using Arstraea.KoreanPatch.Input;
using VRage.Plugins;
using VRage.Utils;

namespace Arstraea.KoreanPatch
{
    public sealed class Plugin : IPlugin
    {
        internal const string DisplayName = "Korean Localization Plugin";
        internal const string DisplayTitle = KoreanText.PluginTitle;
        private bool clientInitialized;

        // Pulsar의 모드 컴파일 콜백. CLR의 Harmony 3은 같은 이름으로 다시 로드된 모드의
        // 메서드를 구별하지 못한다. 직접 패치하는 모드의 재컴파일만 구별하고, 저장 경로에
        // 사용되는 모듈 이름과 원본 스크립트는 그대로 둔다.
        //
        // Pulsar's compilation callback. On CLR, Harmony 3 cannot bind a second mod
        // assembly with the same name. Distinguish recompilations of patched scripts
        // only, preserving the module name used by mod storage and all source trees.
        internal static CSharpCompilation Rewrite(CSharpCompilation compilation, MyApiTarget target)
        {
            if (target != MyApiTarget.Mod) return compilation;
            var name = compilation.AssemblyName;
            switch (name)
            {
                case "1965654081.sbm_RichHudFramework":
                case "758597413.sbm_HUDApi":
                case "1697184408.sbm_BuildVision2":
                case "3841033860.sbm_Sprocket Automation":
                    break;
                default:
                    return compilation;
            }
            if (typeof(Harmony).Assembly.GetName().Version.Major < 3 || !ClientHost.CanRunClient)
                return compilation;

            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (loaded.IsDynamic || !string.Equals(loaded.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                return compilation.WithOptions(compilation.Options.WithModuleName(compilation.SourceModule.Name))
                    .WithAssemblyName(name + ".KoreanPatch." + Guid.NewGuid().ToString("N"));
            }
            return compilation;
        }

        // Init은 창 생성 이후다. 여기서 초기 패치를 뒤늦게 재시도하지 않는다.
        //
        // Init runs after window creation; do not attempt a late bootstrap here.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Init(object gameInstance)
        {
            if (!ClientHost.CanRunClient) return;
            InitClient();
            clientInitialized = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InitClient()
        {
            Localization.LanguageMenu.Install();
            Mods.TextHudFontSupport.Install();
            Mods.RichHudDefaultFont.Install();
            Mods.BuildVisionInput.Install();
            Mods.SprocketInput.Install();
            ImeControlPolicy.InstallSessionHooks();
            Gui.ChatCommandAliases.Install();
            if (ImeBootstrap.CompositionHookInstalled)
            {
                ChatImeSubmission.Install();
                MultilineNavigation.Install();
            }
            Gui.RichTextSpacing.Install();
            Gui.ScriptEditorNotice.Install();
            Gui.DatapadProtection.Install();
            Gui.LocalizationNews.Install();
            MyLog.Default.WriteLine("[Arstraea.KoreanPatch] " + ImeBootstrap.Status);
            MyLog.Default.WriteLine("[Arstraea.KoreanPatch] " + Fonts.FontStartup.Status);
            MyLog.Default.WriteLine("[Arstraea.KoreanPatch] " + Fonts.FontModCompatibility.Status);
            MyLog.Default.WriteLine("[Arstraea.KoreanPatch] " + Localization.LanguageSupport.Status);
            MyLog.Default.WriteLine("[Arstraea.KoreanPatch] Input hooks: Unicode pump=" + UnicodeMessagePump.Installed
                + ", bounded game pump=" + UnicodeMessagePump.BoundedPumpInstalled
                + "; detailed tracing=" + ImeDiagnostics.Enabled);
            if (ImeBootstrap.CompositionHookInstalled) ImeStartupPreparation.Arm();
            if (!ImeBootstrap.WindowInitialized)
                MyLog.Default.WriteLine("[Arstraea.KoreanPatch] IME window initialization was not observed. Enable this plugin in Pulsar and restart. Font installation is separate.");
        }

        public void Update()
        {
            if (!clientInitialized) return;
            UpdateClient();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UpdateClient()
        {
            ImeStartupPreparation.UpdateReadiness();
            Mods.SprocketInput.UpdateFocus();
            ImeBootstrap.UpdateDiagnostics();
            ImeDiagnostics.Flush(line => MyLog.Default.WriteLine(line));
        }

        public void Dispose()
        {
            // 창 수명 중 패치를 해제하면 기본/플러그인 조합 상태가 섞인다. 변경은 재시작으로 적용한다.
            //
            // Keep hooks for the window lifetime; enabling/disabling requires a restart.
        }

        // 폰트 설정은 다음 실행의 파일 준비에 적용한다.
        //
        // Font preferences are applied during file preparation on the next launch.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void OpenConfigDialog()
        {
            if (!clientInitialized || !ClientHost.CanRunClient) return;
            OpenClientConfig();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OpenClientConfig() { Gui.SettingsScreen.Open(); }
    }
}
