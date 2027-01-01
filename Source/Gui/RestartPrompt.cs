using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Arstraea.KoreanPatch.Localization;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace Arstraea.KoreanPatch.Gui
{
    // 공용 예/아니오 창은 게임패드 확인으로 즉시 예를 호출할 수 있다.
    // 이 창은 길게 누르기를 완료한 경우에만 재시작을 허용한다.
    //
    // The stock yes/no dialog can accept a gamepad shortcut immediately.
    // This screen grants approval only on a completed hold.
    internal sealed class RestartPrompt : MyGuiScreenBase
    {
        internal readonly struct OptionChange
        {
            internal readonly string Name;
            internal readonly bool Enabled;

            internal OptionChange(string name, bool enabled)
            {
                Name = name;
                Enabled = enabled;
            }
        }

        private static readonly Vector4 DisabledColor = new Color(255, 150, 150).ToVector4();
        private readonly OptionChange[] changes;
        private HoldButton restart;
        internal bool Confirmed { get; private set; }

        internal RestartPrompt(OptionChange[] changes)
            : base(new Vector2(0.5f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.66f, 0.36f))
        {
            this.changes = changes;
            EnabledBackgroundFade = true;
            CanHideOthers = false;
            CloseButtonEnabled = false;
            m_closeOnEsc = true;
            RecreateControls(true);
        }

        public override string GetFriendlyName() => "KoreanPatchRestart";

        // 저장된 값과 이번 실행에 적용된 값을 비교한다. '나중에'를 선택해도
        // 재시작하거나 저장값을 되돌릴 때까지 해당 항목이 남는다.
        //
        // Compare saved settings with the live session. Deferring keeps each option
        // pending until restart or until its saved value is reverted.
        internal static OptionChange[] PendingOptions(PluginSettings saved,
            bool iconsHidden, bool tracing, bool environmentOverride)
        {
            var result = new List<OptionChange>(2);
            if (saved.HidePlatformIcons != iconsHidden)
                result.Add(new OptionChange(KoreanText.HidePlatformIconsName, saved.HidePlatformIcons));
            if (!environmentOverride && saved.DetailedInputTracing != tracing)
                result.Add(new OptionChange(KoreanText.DetailedInputTracingName, saved.DetailedInputTracing));
            return result.ToArray();
        }

        public override void RecreateControls(bool constructor)
        {
            base.RecreateControls(constructor);
            Line(-0.14f, Label(KoreanText.RestartTitle, 0.9f));
            var separator = new MyGuiControlSeparatorList();
            separator.AddHorizontal(new Vector2(-0.26f, -0.112f), 0.52f);
            Controls.Add(separator);
            Line(-0.08f, Label(KoreanText.RestartExplanation, 0.78f));
            for (int i = 0; i < changes.Length; ++i)
            {
                var change = changes[i];
                Line(-0.012f + (i - (changes.Length - 1) / 2f) * 0.03f,
                    Label(change.Name, color: SettingsScreen.HeadingColor), Label(" - "),
                    change.Enabled ? Label(KoreanText.RestartEnabled) : Label(KoreanText.RestartDisabled, color: DisabledColor));
            }
            Line(0.056f, Label(KoreanText.RestartQuestion, 0.78f));
            restart = new HoldButton(new Vector2(-0.098f, 0.123f), KoreanText.RestartNow, KoreanText.RestartHoldHint);
            var later = new MyGuiControlButton(position: new Vector2(0.098f, 0.123f),
                text: new StringBuilder(KoreanText.RestartLater), textScale: 0.78f,
                onButtonClick: button => CloseScreen());
            // 두 버튼의 실제 배경 중심을 문구의 중심선에 맞춘다.
            //
            // Compensate for the native button's horizontal draw offset on both buttons.
            var padding = MyGuiControlButton.GetVisualStyle(restart.VisualStyle).Padding.TopLeftOffset;
            var shift = new Vector2(padding.X * 0.5f, 0);
            restart.Position += shift;
            later.Position += shift;
            Controls.Add(restart);
            Controls.Add(later);
            FocusedControl = later;
        }

        private static MyGuiControlLabel Label(string text, float scale = 0.8f, Vector4? color = null) =>
            new MyGuiControlLabel(text: text, font: "White", textScale: scale, colorMask: color ?? Vector4.One,
                originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP);

        // 언어 배율을 적용한 실제 라벨 폭을 합산해 색상이 다른 문구도 한 줄로 중앙 정렬한다.
        //
        // Center the entire row using the language-scaled widths of all its colored labels.
        private void Line(float y, params MyGuiControlLabel[] parts)
        {
            float x = 0;
            foreach (var part in parts) x -= part.Size.X * 0.5f;
            foreach (var part in parts)
            {
                part.Position = new Vector2(x, y - part.Size.Y * 0.5f);
                Controls.Add(part);
                x += part.Size.X;
            }
        }

        [DllImport("user32.dll")]
        private static extern System.IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint processId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        // 게임 입력과 창이 서로 다른 스레드에서 실행될 수 있어 UI 스레드의 ActiveForm에 의존하지 않는다.
        //
        // The game and window can run on different threads. Check foreground ownership across threads.
        private static bool InForeground() =>
            GetWindowThreadProcessId(GetForegroundWindow(), out uint processId) != 0 && processId == GetCurrentProcessId();

        public override bool Update(bool hasFocus)
        {
            if (!hasFocus || !InForeground()) restart.ResetHold();
            return base.Update(hasFocus);
        }

        public override void HandleInput(bool receivedFocusInThisUpdate)
        {
            base.HandleInput(receivedFocusInThisUpdate);
            if (receivedFocusInThisUpdate || State != MyGuiScreenState.OPENED || !InForeground()
                || MyScreenManager.GetScreenWithFocus() != this)
            {
                restart.ResetHold();
                return;
            }
            if (!Confirmed && restart.Poll())
            {
                Confirmed = true;
                CloseScreen();
            }
        }
    }
}
