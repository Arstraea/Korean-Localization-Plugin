using System;
using System.Diagnostics;
using Sandbox;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace Arstraea.KoreanPatch.Gui
{
    // 클릭 콜백은 비워 둔다. 한 입력을 처음 누른 시점부터 끊김 없이 유지해야만
    // 완료된다. 다른 키로 바꾸거나 창을 전환한 시간은 누른 시간에 더하지 않는다.
    //
    // Leave the click callback empty. Only one uninterrupted press can complete a hold.
    // Never credit time spent on a different input or with the window inactive.
    internal sealed class HoldButton : MyGuiControlButton
    {
        internal enum Press { None, Mouse, Enter, Space, Gamepad }

        private readonly string caption;
        private readonly double seconds;
        private Press source;
        private double started, last;
        internal float Progress { get; private set; }

        internal HoldButton(Vector2 position, string caption, string hintFormat, double seconds = 2)
            : base(position: position, textScale: 0.78f, toolTip: string.Format(hintFormat, seconds))
        {
            if (!(seconds > 0) || double.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            this.caption = caption;
            this.seconds = seconds;
        }

        internal void ResetHold()
        {
            source = Press.None;
            Progress = 0;
        }

        internal bool Poll()
        {
            var input = MyInput.Static;
            Press fresh = Press.None;
            if (IsMouseOver && input.IsNewPrimaryButtonPressed()) fresh = Press.Mouse;
            else if (HasFocus)
            {
                if (input.IsNewKeyPressed(MyKeys.Enter)) fresh = Press.Enter;
                else if (input.IsNewKeyPressed(MyKeys.Space)) fresh = Press.Space;
                else if (Accept(MyControlStateType.NEW_PRESSED)) fresh = Press.Gamepad;
            }

            Press active = fresh == Press.None ? source : fresh;
            bool down;
            switch (active)
            {
                case Press.Mouse: down = IsMouseOver && input.IsPrimaryButtonPressed(); break;
                case Press.Enter: down = HasFocus && input.IsKeyPress(MyKeys.Enter); break;
                case Press.Space: down = HasFocus && input.IsKeyPress(MyKeys.Space); break;
                case Press.Gamepad: down = HasFocus && Accept(MyControlStateType.PRESSED); break;
                default: return false;
            }
            return Advance(fresh, down, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        }

        private static bool Accept(MyControlStateType state) =>
            MyControllerHelper.IsControl(MyControllerHelper.CX_GUI, MyControlsGUI.ACCEPT, state);

        internal bool Advance(Press fresh, bool down, double now)
        {
            if (!down || !Enabled || !Visible) { ResetHold(); return false; }
            if (fresh != Press.None)
            {
                source = fresh;
                started = last = now;
                Progress = 0;
            }
            if (source == Press.None) return false;
            // 입력 확인이 오래 끊겼다면 정지한 동안의 누름을 추측하지 않는다.
            //
            // Discard gaps in sampling rather than assuming the key stayed down during a stall.
            if (now - last > 0.25) { ResetHold(); return false; }
            last = now;
            Progress = (float)Math.Min(1, (now - started) / seconds);
            if (now - started < seconds) return false;
            source = Press.None;
            return true;
        }

        // 게임은 버튼을 그릴 때만 내부 여백의 절반만큼 위치를 옮긴다.
        // 배경과 같은 시점에 같은 픽셀 좌표로 게이지와 문구를 그린다.
        //
        // The game shifts the button by half its padding during drawing only.
        // Draw the gauge and caption in the same coordinate space as the background.
        protected override void DrawBackground(float transitionAlpha)
        {
            base.DrawBackground(transitionAlpha);
            var top = new Vector2I(MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(GetPositionAbsoluteTopLeft()));
            var size = new Vector2I(MyGuiManager.GetScreenSizeFromNormalizedSize(Size));
            if (size.X < 3 || size.Y < 4) return;
            var strip = GaugeBounds(top, size);
            var center = MyGuiManager.GetNormalizedCoordinateFromScreenCoordinate(
                new Vector2(top.X + size.X * 0.5f, top.Y + (size.Y - strip.Height) * 0.5f));
            var ink = HasHighlight || HasFocus ? new Color(16, 31, 38) : Color.White;
            MyGuiManager.DrawString("White", caption, center, TextScaleWithLanguage, ink * transitionAlpha,
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            Rect(strip, new Color(62, 87, 97) * transitionAlpha);
            var inner = new Rectangle(strip.X + 1, strip.Y + 1, strip.Width - 2, strip.Height - 2);
            Rect(inner, new Color(26, 43, 50) * transitionAlpha);
            inner.Width = (int)(inner.Width * Progress);
            if (inner.Width > 0) Rect(inner, new Color(0, 174, 229) * transitionAlpha);
        }

        internal static Rectangle GaugeBounds(Vector2I top, Vector2I size)
        {
            int height = Math.Max(3, (int)Math.Round(size.Y * 0.15));
            return new Rectangle(top.X, top.Y + size.Y - height, size.X, height);
        }

        private static void Rect(Rectangle bounds, Color color) =>
            MyGuiManager.DrawSpriteBatch(MyGuiConstants.BLANK_TEXTURE, bounds, color, false, true);
    }
}
