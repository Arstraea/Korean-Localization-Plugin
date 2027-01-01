using System;
using System.Diagnostics;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace Arstraea.Shared.Gui
{
    // 화면에 직접 그려 버튼의 클릭 영역과 키보드 포커스를 그대로 유지한다.
    //
    // Draw without a separate input target so pointer and keyboard focus stay with the host.
    internal static class NewBadge
    {
        private const double HoldSeconds = 1.0;
        private const double BlinkSeconds = 0.9;
        private static readonly Stopwatch Animation = new Stopwatch();
        private static readonly Color Gold = new Color(255, 192, 0);
        internal static readonly Vector2 Size = new Vector2(42f / 1440f, 19f / 1080f);

        internal static float TextOpacity(double seconds)
        {
            double phase = seconds % (HoldSeconds + BlinkSeconds);
            if (phase <= HoldSeconds) return 1f;
            return 0.65f + 0.35f * (float)Math.Cos((phase - HoldSeconds) * (2 * Math.PI / BlinkSeconds));
        }

        // 게임은 글자의 시작 좌표를 올림한다. 반올림한 캡슐 안에서 대문자 중심을 맞춘다.
        //
        // The game rounds the text origin up. Align the capitals within the snapped capsule.
        internal static Vector2 TextCenterPixels(int x, int y, int width, int height) =>
            new Vector2(x + width * 0.5f, y + height * (8f / 19f));

        // 기본 버튼은 그릴 때만 패딩의 절반만큼 이동한다. base.Draw 이후 원래 좌표에서 보정한다.
        //
        // Native buttons shift by half their padding only while drawing. Account for it after base.Draw.
        internal static Vector2 ButtonCenter(MyGuiControlButton button)
        {
            var padding = MyGuiControlButton.GetVisualStyle(button.VisualStyle).Padding.TopLeftOffset;
            return button.GetPositionAbsoluteTopLeft() - padding * 0.5f
                + new Vector2(button.Size.X - Size.X * 0.5f - 4f / 1440f, 0);
        }

        internal static void Draw(Vector2 center, float transitionAlpha)
        {
            if (transitionAlpha <= 0) return;
            var pixels = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(center);
            var size = MyGuiManager.GetScreenSizeFromNormalizedSize(Size);
            int width = (int)Math.Round(size.X), height = (int)Math.Round(size.Y);
            if (height < 3 || width < height) return;
            int x = (int)Math.Round(pixels.X - width * 0.5f);
            int y = (int)Math.Round(pixels.Y - height * 0.5f);
            // 기본 단색 텍스처로 같은 폭의 행을 묶어 그린다. 글자만 맥동한다.
            //
            // Batch equal-width rows of the capsule using the stock solid texture. Only the text pulses.
            float radius = height * 0.5f;
            Color black = Color.Black * transitionAlpha;
            int start = 0, inset = -1;
            for (int row = 0; row <= height; row++)
            {
                float dy = row + 0.5f - radius;
                int next = row == height ? -1 : (int)Math.Round(radius - Math.Sqrt(radius * radius - dy * dy));
                if (next == inset) continue;
                if (row > start)
                    MyGuiManager.DrawSpriteBatch(MyGuiConstants.BLANK_TEXTURE,
                        new Rectangle(x + inset, y + start, width - 2 * inset, row - start), black, false, true);
                start = row;
                inset = next;
            }
            var textCenter = MyGuiManager.GetNormalizedCoordinateFromScreenCoordinate(TextCenterPixels(x, y, width, height));
            if (!Animation.IsRunning) Animation.Start();
            float opacity = TextOpacity(Animation.Elapsed.TotalSeconds);
            MyGuiManager.DrawString("White", "NEW", textCenter, 0.48f, Gold * (transitionAlpha * opacity),
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        }
    }
}
