using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Arstraea.KoreanPatch.Localization;
using Arstraea.Shared.Gui;
using HarmonyLib;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens.Helpers;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Game.News;
using VRage.Utils;
using VRageMath;

namespace Arstraea.KoreanPatch.Gui
{
    // 게임 뉴스와 독립된 컨트롤로 구성해 뉴스 생성 자체를 생략하는 플러그인과도 동작한다.
    // 메뉴별 약한 참조를 사용하고, 원래 보이던 게임 뉴스만 잠시 숨겼다가 복원한다.
    //
    // Independent controls also work when another plugin skips stock news creation.
    // Weak menu ownership avoids retaining screens; restore only stock news we hid ourselves.
    internal static class LocalizationNews
    {
        private static readonly ConditionalWeakTable<MyGuiScreenBase, View> views = new ConditionalWeakTable<MyGuiScreenBase, View>();
        private static NewsCatalog catalog;
        private static bool installed;

        internal static void Install()
        {
            if (installed) return;
            try
            {
                var notes = new List<string>();
                string content = Fonts.FontStartup.ContentFolder;
                if (string.IsNullOrEmpty(content)) return;
                catalog = NewsCatalog.Load(Fonts.FontStartup.TranslationResult?.Release, content, notes);
                foreach (string note in notes) Fonts.PatchStartupGate.WriteLog(note);
                if (!catalog.Available) return;
                Type menu = Assembly.Load("SpaceEngineers.Game").GetType("SpaceEngineers.Game.GUI.MyGuiScreenMainMenu", true);
                var method = AccessTools.Method(menu, "RecreateControls", new[] { typeof(bool) })
                    ?? throw new MissingMethodException(menu.FullName, "RecreateControls");
                var pending = new PatchTransaction("Arstraea.KoreanPatch.LocalizationNews");
                pending.Add(method, postfix: new HarmonyMethod(typeof(LocalizationNews), nameof(AfterRecreate)) { priority = Priority.Last });
                var onShow = AccessTools.DeclaredMethod(menu, "OnShow")
                    ?? throw new MissingMethodException(menu.FullName, "OnShow");
                pending.Add(onShow, postfix: new HarmonyMethod(typeof(LocalizationNews), nameof(AfterShow)) { priority = Priority.Last });
                pending.Apply();
                installed = true;
            }
            catch (Exception error)
            {
                Fonts.PatchStartupGate.WriteLog("Localization news unavailable; core features remain active. " + error);
            }
        }

        private static void AfterShow(MyGuiScreenBase __instance)
        {
            View view;
            // 재생성은 현재 선택을 유지하고 메뉴 재진입 때만 표시 순서를 다시 결정한다.
            // Keep the current page on layout rebuilds. Reapply the preference only on menu entry.
            if (MyGuiScreenGamePlay.Static == null && catalog != null && views.TryGetValue(__instance, out view))
                view.Show(catalog.ShowLocalizationFirst);
        }

        private static void AfterRecreate(MyGuiScreenBase __instance, MyGuiControlBase ___m_newsControl)
        {
            if (MyGuiScreenGamePlay.Static != null || catalog == null) return;
            View old;
            bool? previous = views.TryGetValue(__instance, out old) ? old.ShowingKorean : (bool?)null;
            views.Remove(__instance);
            // 다른 플러그인이 건드릴 수 있는 GUI 경계는 실패해도 원래 메뉴를 유지한다.
            // Keep the stock menu functional if the external GUI contract has changed.
            View view = null;
            try
            {
                view = new View(__instance, ___m_newsControl, catalog);
                view.Show(previous ?? catalog.ShowLocalizationFirst);
                views.Add(__instance, view);
            }
            catch (Exception error)
            {
                view?.Remove();
                Fonts.PatchStartupGate.WriteLog("Localization news controls unavailable; stock menu retained. " + error);
            }
        }

        private sealed class Heading : MyGuiControlLabel
        {
            internal bool Unread;

            internal Heading(Vector2 position, string title, bool unread)
                : base(position: position, text: title, textScale: 0.70f, font: "White",
                    colorMask: new Color(92, 209, 229).ToVector4(),
                    originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    maxWidth: 0.145f, isAutoScaleEnabled: true, minimumTextScale: 0.6f)
            { Unread = unread; }

            public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
            {
                base.Draw(transitionAlpha, backgroundTransitionAlpha);
                if (Unread)
                    NewBadge.Draw(GetPositionAbsoluteCenter() + new Vector2((Size.X + NewBadge.Size.X) * 0.5f + 0.005f, 0),
                        transitionAlpha);
            }
        }

        // 게임은 기사 목록을 비동기로 채운다. 내려받은 목록의 첫 기사와 실제 표시 페이지를 구분한다.
        //
        // The stock control fills its list asynchronously. Distinguish its lead story from the page on screen.
        private sealed class NewsToggle : MyGuiControlButton
        {
            private readonly View view;
            private readonly MyGuiControlNews stock;
            private readonly List<MyNewsEntry> entries;
            private readonly FieldInfo page;
            private MyNewsEntry latest;
            private string key;
            internal bool Unread => view.ShowingKorean ? view.releases.GamePending(key) : view.releases.Pending;

            internal NewsToggle(Vector2 right, View view)
                : base(position: right, visualStyle: MyGuiControlButtonStyleEnum.Small,
                    buttonScale: 0.65f, text: new StringBuilder(KoreanText.ShowLocalizationNews), textScale: 0.45f,
                    originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP,
                    onButtonClick: ignored => view.Show(!view.ShowingKorean))
            {
                this.view = view;
                stock = view.restoreGameNews ? view.gameNews as MyGuiControlNews : null;
                if (stock == null) return;
                const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
                entries = typeof(MyGuiControlNews).GetField("m_news", fields)?.GetValue(stock) as List<MyNewsEntry>;
                page = typeof(MyGuiControlNews).GetField("m_currentEntryIndex", fields);
            }

            public override void Update()
            {
                base.Update();
                if (entries == null || page?.FieldType != typeof(int)) return;
                var first = stock.State == MyGuiControlNews.StateEnum.Entries && entries.Count != 0 ? entries[0] : null;
                if (first != latest)
                {
                    latest = first;
                    key = GameKey(first);
                }
                if (view.ShowingKorean || !view.releases.GamePending(key) || !stock.Visible
                    || view.screen.State != MyGuiScreenState.OPENED || MyScreenManager.GetScreenWithFocus() != view.screen
                    || (int)page.GetValue(stock) != 0) return;
                var notes = new List<string>();
                view.releases.MarkGameViewed(key, notes);
                Log(notes);
            }

            public override void Draw(float transitionAlpha, float backgroundTransitionAlpha)
            {
                base.Draw(transitionAlpha, backgroundTransitionAlpha);
                if (Unread) NewBadge.Draw(NewBadge.ButtonCenter(this), transitionAlpha);
            }
        }

        internal static string GameKey(MyNewsEntry entry)
        {
            if (entry == null || (string.IsNullOrWhiteSpace(entry.Version) && string.IsNullOrWhiteSpace(entry.Date)
                && string.IsNullOrWhiteSpace(entry.Title))) return null;
            return entry.Version?.Trim() + "|" + entry.Date?.Trim() + "|" + entry.Title?.Trim();
        }

        private static void Log(List<string> notes)
        {
            foreach (string note in notes) Fonts.PatchStartupGate.WriteLog(note);
        }

        private sealed class View
        {
            internal bool ShowingKorean { get; private set; }
            internal readonly MyGuiScreenBase screen;
            internal readonly MyGuiControlBase gameNews;
            internal readonly bool restoreGameNews;
            internal readonly NewsCatalog releases;
            private readonly MyGuiControlParent panel;
            private readonly MyGuiControlButton confirm, toggle;
            private readonly MyGuiControlCheckbox prefer;
            private readonly MyGuiControlLabel preferenceLabel;
            private readonly Heading packHeading, pluginHeading;
            private readonly List<MyGuiControlBase> added = new List<MyGuiControlBase>();

            internal View(MyGuiScreenBase screen, MyGuiControlBase gameNews, NewsCatalog releases)
            {
                this.screen = screen;
                this.releases = releases;
                this.gameNews = gameNews;
                restoreGameNews = gameNews != null && gameNews.Visible && screen.Controls.Contains(gameNews);
                Vector2 size = gameNews?.Size ?? new Vector2(0.4f, 0.28f);
                Vector2 anchor = gameNews?.Position ?? MyGuiManager.ComputeFullscreenGuiCoordinate(
                    MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_BOTTOM, 54, 54) - 5f * MyGuiConstants.MENU_BUTTONS_POSITION_DELTA;
                var align = gameNews?.OriginAlign ?? MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP;
                Vector2 topLeft = MyUtils.GetCoordTopLeftFromAligned(anchor, size, align);
                panel = new MyGuiControlParent(position: topLeft, size: size);
                panel.OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
                panel.Name = "KoreanPatchNews";
                // 기본 뉴스는 복합 텍스처 두 레이어에 흰색 마스크를 적용한다.
                // 부모에 어두운 색을 곱하면 원래 회청색 배경과 테두리가 검게 변한다.
                //
                // Stock news draws two composite-texture layers with white masks.
                // A dark parent tint turns its blue-grey background and border black.
                panel.BackgroundTexture = null;
                panel.Elements.Add(new MyGuiControlCompositePanel { Size = size,
                    ColorMask = new Vector4(1f, 1f, 1f, 0.8f), BackgroundTexture = MyGuiConstants.TEXTURE_NEWS_BACKGROUND });
                panel.Elements.Add(new MyGuiControlCompositePanel { Size = size, Position = new Vector2(size.X - 0.004f, 0f),
                    ColorMask = Vector4.One, BackgroundTexture = MyGuiConstants.TEXTURE_NEWS_BACKGROUND_BlueLine });
                float half = (size.Y - 0.024f - 0.008f) * 0.5f;
                float contentTop = -size.Y * 0.5f + 0.012f
                    + MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(0f, -8f)).Y;
                packHeading = Section(KoreanText.PackNewsHeading, releases.Pack, releases.PackPending, contentTop, half, size.X, flushTop: true);
                pluginHeading = Section(KoreanText.PluginNewsHeading, releases.Plugin, releases.PluginPending, contentTop + half + 0.008f, half, size.X);
                // 실제 화면의 픽셀 보정값을 GUI 좌표로 변환해 버튼 행만 이동한다.
                //
                // Convert the requested screen-pixel offset for the action row only.
                Vector2 right = topLeft + new Vector2(size.X, size.Y + 0.006f)
                    + MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(4f, 6f));
                var actionStyle = NewsButtonStyle();
                toggle = new NewsToggle(right, this) { CustomStyle = actionStyle };
                float extraHeight = MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(0f, 6f)).Y;
                toggle.Size = new Vector2(toggle.Size.X * 1.5f, toggle.Size.Y + extraHeight);
                confirm = new MyGuiControlButton(position: right - new Vector2(toggle.Size.X + 0.008f, 0f),
                    visualStyle: MyGuiControlButtonStyleEnum.Small, buttonScale: 0.65f,
                    text: new StringBuilder(KoreanText.Confirm), textScale: 0.45f,
                    originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP, onButtonClick: Confirm)
                    { CustomStyle = actionStyle };
                confirm.Size = new Vector2(confirm.Size.X * 1.5f, confirm.Size.Y + extraHeight);
                float middle = right.Y + toggle.Size.Y * 0.5f;
                prefer = new MyGuiControlCheckbox(visualStyle: MyGuiControlCheckboxStyleEnum.Debug,
                    isChecked: releases.PreferLocalization);
                prefer.Position = new Vector2(topLeft.X + 0.004f + prefer.Size.X * 0.5f, middle);
                prefer.IsCheckedChanged += PreferenceChanged;
                float labelLeft = prefer.Position.X + prefer.Size.X * 0.5f + 0.006f;
                preferenceLabel = new MyGuiControlLabel(position: new Vector2(labelLeft, middle),
                    text: KoreanText.PreferLocalizationNews, textScale: 0.49f, font: "White",
                    maxWidth: Math.Max(0.04f, confirm.Position.X - confirm.Size.X - labelLeft - 0.004f),
                    isAutoScaleEnabled: true, minimumTextScale: 0.34f,
                    originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                // 구성 완료 후에만 화면에 추가해 생성 실패가 메뉴에 잔여 컨트롤을 남기지 않게 한다.
                // Publish controls only after construction succeeds, keeping failures out of the menu.
                try { Add(panel); Add(toggle); Add(confirm); Add(prefer); Add(preferenceLabel); }
                catch { Remove(); throw; }
            }

            private void Add(MyGuiControlBase control) { added.Add(control); screen.Controls.Add(control); }

            // 기본 버튼은 위쪽 여백으로 배경 위치도 조정한다. 뉴스 버튼에만 아래 여백을 맞춘다.
            //
            // The native button also uses top padding to position its background. Match only the
            // bottom padding in a local style so other buttons and the badge keep their positions.
            private static MyGuiControlButton.StyleDefinition NewsButtonStyle()
            {
                var style = MyGuiControlButton.GetVisualStyle(MyGuiControlButtonStyleEnum.Small);
                var padding = style.Padding;
                padding.Bottom = padding.Top;
                return new MyGuiControlButton.StyleDefinition
                {
                    Padding = padding, SizeOverride = style.SizeOverride,
                    NormalFont = style.NormalFont, HighlightFont = style.HighlightFont,
                    NormalTexture = style.NormalTexture, HighlightTexture = style.HighlightTexture,
                    FocusTexture = style.FocusTexture, ActiveTexture = style.ActiveTexture,
                    OverrideTexture = style.OverrideTexture, BackgroundColor = style.BackgroundColor,
                    TextColor = style.TextColor, TextColorHighlight = style.TextColorHighlight,
                    TextColorFocus = style.TextColorFocus, TextColorActive = style.TextColorActive,
                    Underline = style.Underline, UnderlineHighlight = style.UnderlineHighlight,
                    MouseOverCursor = style.MouseOverCursor
                };
            }

            private void PreferenceChanged(MyGuiControlCheckbox checkbox)
            {
                var notes = new List<string>();
                releases.SetPreference(checkbox.IsChecked, notes);
                Log(notes);
            }

            private Heading Section(string title, ReleaseMetadata release, bool unread, float y, float height, float width, bool flushTop = false)
            {
                // 제목과 버전/날짜 뒤에만 옅은 검정 띠를 그려 본문과 구분한다.
                //
                // Shade only the title/version/date band, leaving the stock body background intact.
                float bandTop = flushTop ? -panel.Size.Y * 0.5f : y - 0.003f;
                panel.Elements.Add(new MyGuiControlPanel(position: new Vector2(-width * 0.5f, bandTop),
                    size: new Vector2(width, y + 0.028f - bandTop), backgroundColor: new Vector4(0f, 0f, 0f, 0.5f),
                    texture: MyGuiConstants.BLANK_TEXTURE, originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP));
                float left = -width * 0.5f + 0.018f, right = width * 0.5f - 0.018f;
                var heading = new Heading(new Vector2(left, y + 0.012f), title, unread);
                panel.Controls.Add(heading);
                Metadata(release == null ? "" : string.Format(KoreanText.NewsVersion, release.Version), right, y, width);
                float twoPixels = MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(0f, 2f)).Y;
                Metadata(release?.PublishedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", right, y + 0.014f - twoPixels, width);
                string text = FormatBody(release);
                float bodyTop = 0.031f + MyGuiManager.GetNormalizedSizeFromScreenSize(new Vector2(0f, 5f)).Y;
                panel.Controls.Add(new DragScrollText(new Vector2(left + 0.011f, y + bodyTop),
                    new Vector2(width - 0.047f, height - bodyTop), text));
                return heading;
            }

            private void Metadata(string text, float right, float y, float width)
            {
                panel.Controls.Add(new MyGuiControlLabel(position: new Vector2(right, y), text: text,
                    textScale: 0.42f, font: "White", maxWidth: width - 0.224f, isAutoScaleEnabled: true,
                    minimumTextScale: 0.28f, originAlign: MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP));
            }

            internal void Show(bool korean)
            {
                ShowingKorean = korean;
                panel.Visible = korean;
                confirm.Visible = korean;
                prefer.Visible = preferenceLabel.Visible = korean;
                toggle.Visible = !korean || restoreGameNews;
                toggle.Text = korean ? KoreanText.ShowGameNews : KoreanText.ShowLocalizationNews;
                if (restoreGameNews) gameNews.Visible = !korean;
                // 감춰진 버튼이 키보드 포커스를 붙잡지 않게 한다.
                // Do not let a hidden action retain keyboard focus.
                if (ReferenceEquals(screen.FocusedControl, confirm) || ReferenceEquals(screen.FocusedControl, toggle)
                    || (!korean && ReferenceEquals(screen.FocusedControl, prefer)))
                    screen.FocusedControl = toggle.Visible ? toggle : null;
            }

            private void Confirm(MyGuiControlButton ignored)
            {
                var notes = new List<string>();
                releases.Confirm(notes);
                Log(notes);
                packHeading.Unread = releases.PackPending;
                pluginHeading.Unread = releases.PluginPending;
                Show(false);
            }

            internal void Remove()
            {
                foreach (var control in added) screen.Controls.Remove(control);
                if (restoreGameNews) gameNews.Visible = true;
            }
        }

        internal static string FormatBody(ReleaseMetadata release)
        {
            if (release == null) return KoreanText.NewsUnavailable;
            string items = release.Changes == null || release.Changes.Length == 0 ? ""
                : "* " + string.Join("\n* ", release.Changes);
            if (!string.IsNullOrEmpty(release.Introduction))
                return release.Introduction + (items.Length == 0 ? "" : "\n\n" + items);
            return items.Length == 0 ? KoreanText.NewsEmpty : items;
        }
    }
}
