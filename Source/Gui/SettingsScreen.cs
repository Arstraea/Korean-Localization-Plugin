using Arstraea.KoreanPatch.Localization;
using System;
using System.Runtime.CompilerServices;
using System.Text;
using Arstraea.KoreanPatch.Fonts;
using Sandbox;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace Arstraea.KoreanPatch.Gui
{
    // 게임 GUI는 Pulsar의 설정 콜백에서만 생성한다. 시작 전 파일 준비 UI와 분리하여
    // Preloader에서 GUI/렌더러의 정적 초기화를 유발하지 않는다.
    //
    // Construct game GUI only from Pulsar's settings callback. Keep it separate from
    // the pre-game preparation UI to avoid initializing GUI/render state in Preloader.
    internal sealed class SettingsScreen : MyGuiScreenBase
    {
        private const float Left = -0.32f;
        private const float Width = 0.64f;
        private const float Indent = 0.015f;
        private const float SectionRowOffset = 0.05f;
        private const float InputHeading = -0.29f;
        private const float LanguageRow = InputHeading + SectionRowOffset;
        private const float EditorRow = LanguageRow + 0.065f;
        private const float FontHeading = -0.035f;
        private const float FontRow = FontHeading + SectionRowOffset;
        private const float LogHeading = 0.12f;
        private const float LogTop = LogHeading + SectionRowOffset;
        private const float FooterSeparator = 0.30f;
        private const float LogBottomGap = 0.03f;
        private const float ValueLeft = -0.075f;
        internal static readonly Vector4 HeadingColor = new Color(92, 209, 229).ToVector4();
        private static readonly Vector4 CopyErrorColor = new Color(UiTextColors.SoftRedR, UiTextColors.SoftRedG, UiTextColors.SoftRedB).ToVector4();
        private static SettingsScreen active;
        private MyGuiControlCheckbox hideIcons;
        private MyGuiControlCombobox inputLanguage;
        private MyGuiControlCheckbox vanillaEditor;
        private MyGuiControlCheckbox detailedInputTracing;
        private bool finishing;
        private string preparationReport;
        private MyGuiControlLabel copyFeedback;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Open()
        {
            if (active != null) return;
            var screen = new SettingsScreen();
            screen.Closed += (closed, isUnloading) => { if (ReferenceEquals(active, closed)) active = null; };
            active = screen;
            try { MyGuiSandbox.AddScreen(screen); }
            catch { active = null; throw; }
        }

        private SettingsScreen()
            : base(new Vector2(0.5f, 0.5f), MyGuiConstants.SCREEN_BACKGROUND_COLOR, new Vector2(0.72f, 0.80f),
                backgroundTransition: MySandboxGame.Config.UIBkOpacity, guiTransition: MySandboxGame.Config.UIOpacity)
        {
            EnabledBackgroundFade = true;
            CloseButtonEnabled = true;
            RecreateControls(true);
        }

        public override string GetFriendlyName() => "KoreanPatchSettings";

        public override void RecreateControls(bool constructor)
        {
            // 해상도/GUI 재구성 시에도 저장하지 않은 체크 상태를 유지한다.
            // Preserve the unsaved selection across GUI recreation (e.g. resolution changes).
            bool selected = hideIcons == null ? PluginSettings.Current.HidePlatformIcons : hideIcons.IsChecked;
            long language = inputLanguage == null ? (long)PluginSettings.Current.InputLanguage : inputLanguage.GetSelectedKey();
            bool vanilla = vanillaEditor == null ? PluginSettings.Current.VanillaScriptEditor : vanillaEditor.IsChecked;
            bool trace = detailedInputTracing?.IsChecked ?? PluginSettings.Current.DetailedInputTracing;
            base.RecreateControls(constructor);
            AddCaption(Plugin.DisplayTitle, captionScale: 0.75f);
            Heading(KoreanText.InputSettingsHeading, InputHeading);
            const string languageHelp = KoreanText.InputLanguageTooltip;
            var languageLabel = Label(KoreanText.InputLanguageLabel, LanguageRow, 0.78f);
            languageLabel.Position += new Vector2(Indent, 0f);
            languageLabel.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            languageLabel.SetToolTip(languageHelp);
            const string editorHelp = KoreanText.ScriptEditorInputTooltip;
            vanillaEditor = new MyGuiControlCheckbox(position: new Vector2(0.29f, EditorRow), isChecked: vanilla, toolTip: editorHelp);
            // 설명과 선택은 한 줄로 배치하고 입력 컨트롤의 오른쪽 끝을 체크박스와 맞춘다.
            //
            // Keep the label and selector on one row, with their value column ending at the checkbox edge.
            float valueRight = vanillaEditor.Position.X + vanillaEditor.Size.X * 0.5f;
            inputLanguage = new MyGuiControlCombobox(position: new Vector2(valueRight, LanguageRow),
                size: new Vector2(valueRight - ValueLeft, 0.04f), isAutoscaleEnabled: true, minTextScale: 0.48f);
            inputLanguage.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER;
            inputLanguage.AddItem(0, new StringBuilder(KoreanText.RememberPreviousInput));
            inputLanguage.AddItem(1, new StringBuilder(KoreanText.RememberEachInput));
            inputLanguage.AddItem(2, new StringBuilder(KoreanText.EnglishExceptChat));
            inputLanguage.AddItem(3, new StringBuilder(KoreanText.AlwaysEnglish));
            inputLanguage.SelectItemByKey(language);
            inputLanguage.SetToolTip(languageHelp);
            Controls.Add(inputLanguage);
            var editorLabel = Label(KoreanText.ScriptEditorInputLabel, EditorRow, 0.72f);
            editorLabel.Position += new Vector2(Indent, 0f);
            editorLabel.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            editorLabel.SetToolTip(editorHelp);
            Controls.Add(vanillaEditor);
            Heading(KoreanText.FontSettingsHeading, FontHeading);
            const string iconHelp = KoreanText.HidePlatformIconsTooltip;
            var option = Label(KoreanText.HidePlatformIconsLabel, FontRow, 0.78f);
            option.Position += new Vector2(Indent, 0f);
            option.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER;
            option.SetToolTip(iconHelp);
            hideIcons = new MyGuiControlCheckbox(position: new Vector2(0.29f, FontRow),
                isChecked: selected, toolTip: iconHelp);
            Controls.Add(hideIcons);

            float logRuleY = Heading(KoreanText.RunLogsHeading, LogHeading);
            detailedInputTracing = AddTracingOption(this, trace);

            preparationReport = PreparationReport.Snapshot();
            var details = CreateLogBody(valueRight, preparationReport);
            Controls.Add(details);
            // 세로 스크롤바는 텍스트 영역 상단에서 시작한다. 구분선과 그 상단의 중간을
            // 기준으로 하되 실제 화면 검토에 따라 왼쪽 8px·아래 3px를 보정한다.
            // 픽셀을 현재 GUI 좌표로 변환하여 해상도가 바뀌어도 같은 이동량을 사용한다.
            //
            // Start from the midpoint of the heading rule and the text area's scrollbar top,
            // then apply the visually reviewed offset: 8px left and 3px down. Convert pixels
            // to current GUI coordinates so a resolution change preserves the displacement.
            Vector2 copyBasePosition = new Vector2(valueRight, (logRuleY + details.Position.Y) * 0.5f);
            Vector2 copyPosition = copyBasePosition
                + MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(-8f, 3f));
            // 기본 버튼은 스타일의 최소 크기로 다시 커진다. 작은 스타일을 축소하고
            // 오른쪽 원점으로 정렬해 호버·문구 변경 때도 값 영역 끝을 유지한다.
            //
            // The default style restores its minimum size. Scale the small style and
            // right-anchor it so hover/text updates retain the common value-column edge.
            var copy = new MyGuiControlButton(position: copyPosition,
                visualStyle: MyGuiControlButtonStyleEnum.Small, buttonScale: 0.65f,
                text: new StringBuilder(KoreanText.CopyDetails), textScale: 0.45f,
                originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER,
                onButtonClick: CopyPreparationReport);
            Controls.Add(copy);
            // 결과 문구는 기존 위치를 유지한다. 버튼의 시각적 보정을 함께 적용하지 않는다.
            //
            // Keep feedback at its existing position, independent of the button's visual offset.
            copyFeedback = Label("", copyBasePosition.Y, 0.45f);
            copyFeedback.Position = copyBasePosition - new Vector2(copy.Size.X + 0.012f, 0f);
            copyFeedback.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER;

            var separator = new MyGuiControlSeparatorList();
            separator.AddHorizontal(new Vector2(Left, FooterSeparator), Width);
            Controls.Add(separator);
            var save = new MyGuiControlButton(position: new Vector2(-0.14f, 0.35f),
                text: new StringBuilder(KoreanText.Save), textScale: 0.72f, onButtonClick: Save);
            Controls.Add(save);
            Controls.Add(new MyGuiControlButton(position: new Vector2(0.14f, 0.35f),
                text: new StringBuilder(KoreanText.Cancel), textScale: 0.72f,
                onButtonClick: button => Canceling()));
            FocusedControl = inputLanguage;
        }

        internal static MyGuiControlCheckbox AddTracingOption(MyGuiScreenBase screen, bool selected)
        {
            float pixel = MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(0f, 1f)).Y;
            float row = LogTop - 0.018f + 4f * pixel;
            const string help = KoreanText.DetailedInputTracingTooltip;
            var label = new MyGuiControlLabel(position: new Vector2(Left + Indent, row),
                text: KoreanText.DetailedInputTracingLabel, font: "White", textScale: 0.72f,
                originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
            label.SetToolTip(help);
            screen.Controls.Add(label);
            const MyGuiControlCheckboxStyleEnum style = MyGuiControlCheckboxStyleEnum.Debug;
            var checkbox = new MyGuiControlCheckbox(visualStyle: style, isChecked: selected, toolTip: help);
            checkbox.Position = new Vector2(label.Position.X + label.Size.X + 0.02f + checkbox.Size.X / 2, row);
            // 로그 드래그와 클릭 영역 사이에 1픽셀을 남긴다. 게임이 포커스 변경 때 크기를
            // 다시 적용하므로 공유 스타일을 바꾸지 않고 이 체크박스에만 크기를 지정한다.
            //
            // Keep a pixel between the hit box and the draggable log. The game reapplies size on
            // focus changes, so override the size locally without modifying the shared style.
            float maxHeight = 2f * (LogTop - row - pixel);
            if (checkbox.Size.Y > maxHeight && maxHeight > 0)
            {
                var original = MyGuiControlCheckbox.GetVisualStyle(style);
                checkbox.ApplyStyle(new MyGuiControlCheckbox.StyleDefinition
                {
                    NormalCheckedTexture = original.NormalCheckedTexture,
                    NormalUncheckedTexture = original.NormalUncheckedTexture,
                    HighlightCheckedTexture = original.HighlightCheckedTexture,
                    HighlightUncheckedTexture = original.HighlightUncheckedTexture,
                    FocusCheckedTexture = original.FocusCheckedTexture,
                    FocusUncheckedTexture = original.FocusUncheckedTexture,
                    SizeOverride = checkbox.Size * (maxHeight / checkbox.Size.Y)
                });
            }
            screen.Controls.Add(checkbox);
            return checkbox;
        }

        internal static DragScrollText CreateLogBody(float valueRight, string report) =>
            new DragScrollText(new Vector2(Left + Indent, LogTop),
                new Vector2(valueRight - Left - Indent, FooterSeparator - LogBottomGap - LogTop), report,
                new Color(184, 184, 184));

        private float Heading(string text, float y)
        {
            var label = Label(text, y, 0.8f, HeadingColor);
            // 실제 글자 폭 뒤에서 선을 시작하여 폰트/GUI 배율에 따라 제목과 겹치지 않게 한다.
            //
            // Start after the measured label so font/GUI scaling cannot put the rule through the title.
            float offset = label.Size.X + 0.012f;
            float ruleY = y + label.Size.Y * 0.5f;
            if (offset >= Width) return ruleY;
            var rule = new MyGuiControlSeparatorList();
            rule.AddHorizontal(new Vector2(Left + offset, ruleY), Width - offset);
            Controls.Add(rule);
            return ruleY;
        }

        private MyGuiControlLabel Label(string text, float y, float scale, Vector4? color = null)
        {
            var label = new MyGuiControlLabel(position: new Vector2(Left, y), text: text,
                font: "White", textScale: scale, colorMask: color,
                originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP);
            Controls.Add(label);
            return label;
        }

        private void Save(MyGuiControlButton button)
        {
            if (finishing) return;
            // 한영 설정은 다음 입력부터, 폰트와 상세 추적은 다음 실행부터 적용한다. 저장 실패 시 편집을 유지한다.
            //
            // Apply input mode on next entry, fonts and tracing on next launch. Keep edits on failure.
            try
            {
                PluginSettings.Save(new PluginSettings { HidePlatformIcons = hideIcons.IsChecked,
                    InputLanguage = (Input.InputLanguagePolicy)inputLanguage.GetSelectedKey(),
                    VanillaScriptEditor = vanillaEditor.IsChecked, DetailedInputTracing = detailedInputTracing.IsChecked });
            }
            catch (Exception error)
            {
                MyLog.Default.WriteLine("[Arstraea.KoreanPatch] Settings save failed: " + error);
                MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(
                    messageCaption: new StringBuilder(Plugin.DisplayName),
                    messageText: new StringBuilder(string.Format(KoreanText.SettingsSaveFailed, error.Message))));
                return;
            }
            FinishEditing(cancelled: false);
        }

        // 취소 버튼, Esc, X는 편집 중인 값을 저장하지 않고 기존 저장값만 확인한다.
        // 팝업 종료와 게임 종료에 쓰이는 CloseScreen에서는 다시 묻지 않는다.
        //
        // Cancel, Escape and X check only persisted values. Keep the prompt out of
        // CloseScreen so dismissing it or unloading the game cannot open another one.
        protected override void Canceling() => FinishEditing(cancelled: true);

        private void FinishEditing(bool cancelled)
        {
            if (finishing || State == MyGuiScreenState.CLOSING || State == MyGuiScreenState.CLOSED) return;
            finishing = true;
            var changes = RestartPrompt.PendingOptions(PluginSettings.Current,
                FontStartup.HidePlatformIcons, Input.ImeDiagnostics.Enabled, Input.ImeDiagnostics.EnvironmentOverride);
            if (changes.Length == 0)
            {
                if (cancelled) base.Canceling();
                else CloseScreen();
                return;
            }

            try
            {
                var prompt = new RestartPrompt(changes);
                prompt.Closed += (screen, unloading) =>
                {
                    if (unloading || State == MyGuiScreenState.CLOSING || State == MyGuiScreenState.CLOSED) return;
                    CloseScreen();
                    if (prompt.Confirmed) PulsarRestart.Request();
                };
                MyGuiSandbox.AddScreen(prompt);
            }
            catch (Exception error)
            {
                CloseScreen();
                PulsarRestart.Unavailable(error);
            }
        }

        private void CopyPreparationReport(MyGuiControlButton button)
        {
            try
            {
                PreparationReport.Copy(preparationReport);
                copyFeedback.ColorMask = Vector4.One;
                copyFeedback.Text = KoreanText.LogsCopied;
            }
            catch (Exception error)
            {
                copyFeedback.ColorMask = CopyErrorColor;
                copyFeedback.Text = KoreanText.LogsCopyFailed;
                MyLog.Default.WriteLine("[Arstraea.KoreanPatch] Preparation report copy failed: " + error);
            }
        }
    }
}
