using System.Reflection;
using System.Text;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace Arstraea.KoreanPatch.Gui
{
    internal sealed class DragScrollText : MyGuiControlMultilineText
    {
        private static readonly FieldInfo thumbSize = typeof(MyScrollbar).GetField("m_caretSize",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private float lastY, travel;

        internal DragScrollText(Vector2 position, Vector2 size, string text, Color? textColor = null)
            : base(position: position, size: size, font: "White", textScale: 0.58f,
                textAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
                textBoxAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
                drawScrollbarV: true, drawScrollbarH: false, selectable: false)
        {
            OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
            // 게임은 본문을 줄로 나눌 때 색을 복사한다. 스크롤바 색은 그대로 둔다.
            //
            // The game copies the color when laying out text. Leave the scrollbar tint alone.
            if (textColor.HasValue) TextColor = textColor.Value;
            Text = new StringBuilder(text);
        }

        public override MyGuiControlBase HandleInput()
        {
            if (!Visible || Owner?.Visible != true) { travel = 0; return null; }

            // 휠과 스크롤바는 게임에 맡긴다. 본문에서 시작한 드래그만 이 컨트롤이
            // 계속 받아 커서가 영역을 벗어나도 처음 잡은 내용만 움직인다.
            //
            // Let the game handle the wheel and scrollbar. Capture only body presses
            // so moving outside the control keeps moving the original text.
            var handled = base.HandleInput();
            var bar = ScrollbarV;
            if (!Enabled || !bar.Visible || bar.MaxSize <= bar.PageSize || !MyInput.Static.IsPrimaryButtonPressed())
            {
                travel = 0;
                return handled;
            }

            float y = MyGuiManager.MouseCursorPosition.Y;
            if (MyInput.Static.IsNewPrimaryButtonPressed())
            {
                // 손잡이 높이는 최소 크기 제한이 있으므로 실제 배치값을 누를 때 한 번 읽는다.
                // 게임이 이 필드를 바꾸면 기본 스크롤 조작만 유지한다.
                //
                // The thumb has a minimum height. Read its actual layout once per press.
                // If the field changes, leave native scrolling intact.
                travel = 0;
                if (handled == null && IsMouseOver && !bar.IsInDomainCaret && thumbSize?.GetValue(bar) is Vector2 thumb)
                    travel = bar.Size.Y - thumb.Y;
                lastY = y;
            }
            if (travel <= 0) return handled;

            // 본문을 위로 밀면 아래 내용이 보인다. 이동량은 손잡이와 같다.
            //
            // Dragging the text up reveals later lines at the same sensitivity as the thumb.
            bar.ChangeValue((lastY - y) * (bar.MaxSize - bar.PageSize) / travel);
            lastY = y;
            return this;
        }
    }
}
