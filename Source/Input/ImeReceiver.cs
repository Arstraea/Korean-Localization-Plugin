using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace Arstraea.KoreanPatch.Input
{
    // 표준 EDIT/TextBox는 자체 문서와 IME 편집 상태를 갖는다. 게임 표시만 갱신하고
    // 그 편집 메시지를 가로채면 Windows가 보는 문서와 실제 입력창이 어긋날 수 있다.
    // 편집 기능이 없는 창으로 IMM 메시지를 받고 게임의 기존 입력 큐에 전달한다.
    //
    // A native EDIT owns a document and IME editing state. Intercepting its edits
    // while updating only the game can desynchronize that document. Receive IMM
    // messages on a non-editing control and retain the game's existing input queue.
    internal sealed class ImeReceiver : Control
    {
        internal delegate bool MessageHandler(ref Message message);
        private static readonly ConditionalWeakTable<Control, ImeReceiver> receivers = new ConditionalWeakTable<Control, ImeReceiver>();
        private static PropertyInfo processorInstance;
        private static MethodInfo processorWndProc;
        private readonly MessageHandler handler;
        private volatile int navigationEpoch;
        private volatile int compositionRevision;
        internal int CompositionRevision => compositionRevision;
        private volatile int candidateLists;
        internal int NavigationEpoch => navigationEpoch;
        internal bool ChoosingCandidate => candidateLists != 0;

        // 창 스레드에서만 후보 목록과 포커스 세대를 갱신한다. 이전 창/조합의
        // 확정 요청이 새 조합을 종료하거나 한자 후보 선택을 가로채지 않게 한다.
        //
        // Only the window thread advances this generation. A stale request must
        // neither complete a new composition nor intercept Hanja candidate keys.
        private void ObserveNavigation(ref Message message)
        {
            switch (message.Msg)
            {
                case 0x0282: // WM_IME_NOTIFY
                    int mask = unchecked((int)message.LParam.ToInt64());
                    if (message.WParam.ToInt64() == 5) // IMN_OPENCANDIDATE
                    {
                        candidateLists |= mask == 0 ? 1 : mask;
                        navigationEpoch++;
                    }
                    else if (message.WParam.ToInt64() == 4) // IMN_CLOSECANDIDATE
                        candidateLists &= mask == 0 ? 0 : ~mask;
                    break;
                case 0x0008: // WM_KILLFOCUS
                case 0x0051: // WM_INPUTLANGCHANGE
                    ImeControlPolicy.CancelFocusCheck(this);
                    candidateLists = 0;
                    navigationEpoch++;
                    break;
                case 0x010d: // WM_IME_STARTCOMPOSITION
                    ImeControlPolicy.CancelFocusCheck(this);
                    navigationEpoch++;
                    break;
                case 0x010e: // WM_IME_ENDCOMPOSITION
                case 0x010f: // WM_IME_COMPOSITION
                    compositionRevision++;
                    break;
                case 0x0100: // WM_KEYDOWN
                    if (message.WParam.ToInt64() == (int)Keys.Escape) navigationEpoch++;
                    break;
            }
        }

        internal ImeReceiver(MessageHandler handler)
        {
            this.handler = handler;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = false;
        }

        internal static void Configure(PropertyInfo instance, MethodInfo wndProc)
        {
            processorInstance = instance;
            processorWndProc = wndProc;
        }

        internal static Control ExistingOrOriginal(Control original)
        {
            ImeReceiver receiver;
            return original != null && receivers.TryGetValue(original, out receiver) ? receiver : original;
        }

        internal static Control GetOrCreate(Control original)
        {
            ImeReceiver receiver;
            if (receivers.TryGetValue(original, out receiver)) return receiver;
            if (original.Parent == null || processorInstance == null) return original;
            object processor = processorInstance.GetValue(null);
            if (processor == null) return original;
            var callback = (MessageHandler)Delegate.CreateDelegate(typeof(MessageHandler), processor, processorWndProc);
            receiver = new ImeReceiver(callback) { Bounds = original.Bounds, ImeMode = ImeMode.Disable };
            // 기존 컨트롤의 자체 포커스 회수를 끄고, 새 창은 같은 부모 수명으로 관리한다.
            //
            // Disable the old receiver's auto-focus; the new child shares its parent's lifetime.
            original.GetType().GetProperty("AutoFocusing")?.SetValue(original, false);
            original.TabStop = false;
            original.ImeMode = ImeMode.Disable;
            original.Parent.Controls.Add(receiver);
            receivers.Add(original, receiver);
            ImeHealthProbe.Attach(receiver);
            ImeDiagnostics.Record("plain-receiver-created", health: true);
            return receiver;
        }

        protected override bool IsInputKey(Keys keyData) { return true; }

        // WM_CHAR는 모두 게임 입력 경로의 책임이다. 일반 문자까지 부모의
        // 메뉴 접근 키로 탐색하지 않게 하며 Enter/Tab 억제는 키 이벤트 정책에 맡긴다.
        //
        // WM_CHAR belongs to game input, not parent mnemonics. Keep ordinary text
        // out of menu lookup; Enter/Tab suppression remains with the key event policy.
        protected override bool IsInputChar(char charCode) { return true; }

        // 게임 단축키에서 만들어진 SYSCHAR/SYSDEADCHAR에는 WinForms 메뉴 역할이 없다.
        // DoEvents의 메뉴 전처리와 직접 dispatch의 기본 처리 양쪽을 막아 경고음을 피한다.
        // 다른 SYSKEYDOWN/UP은 기존 경로를 유지해 물리 키 입력과 시스템 단축키를 건드리지 않는다.
        //
        // SYSCHAR/SYSDEADCHAR generated by game shortcuts have no WinForms menu role here.
        // Stop both DoEvents menu preprocessing and direct default dispatch to avoid beeps.
        // Leave other SYSKEYDOWN/UP on their existing route for physical input and system shortcuts.
        public override bool PreProcessMessage(ref Message message)
        {
            if (message.Msg == 0x0106 || message.Msg == 0x0107) return true;
            return base.PreProcessMessage(ref message);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // F10의 기본 처리는 메뉴 활성화용이다. 게임은 물리 키를 별도로 읽으므로
            // 숨겨진 수신부의 키 이벤트만 처리 완료해 네이티브 메뉴 상태를 만들지 않는다.
            //
            // F10's default handling activates a menu. The game reads physical keys
            // separately; handle only this receiver's event to avoid native menu state.
            if (e.KeyCode == Keys.F10) e.Handled = true;
            // Enter의 WM_CHAR는 엔진이 KeypressEnter로 큐에 넣어 여러 줄 편집의 줄바꿈을 만든다.
            // 여러 줄 편집만 Return을 허용한다. 한 줄 입력은 키 이벤트로 확인/전송하므로 중복을 막는다.
            //
            // Enter's WM_CHAR queues engine KeypressEnter for multiline editing. Single-line
            // controls accept/send via physical key events; keep suppressing their duplicate character.
            if (e.Control || e.KeyCode == Keys.Tab || e.KeyCode == Keys.Escape
                || (e.KeyCode == Keys.Return && !ImeControlPolicy.AllowsLineBreak))
                e.SuppressKeyPress = true;
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F10) e.Handled = true;
            base.OnKeyUp(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (!ImeDiagnostics.WantsDetail)
            {
                ProcessNativeMessage(ref message);
                return;
            }
            int kind = message.Msg;
            bool traced = kind == 0x010d || kind == 0x010e || kind == 0x010f || kind == 0x0288;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            long origin = traced ? ImeDiagnostics.Record("receiver-dispatch-enter", flags: kind,
                metadata: "receiver=" + ImeHealthProbe.Id(this)) : 0;
            try { ProcessNativeMessage(ref message); }
            finally
            {
                long elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000 / System.Diagnostics.Stopwatch.Frequency;
                if (traced || elapsed >= 100)
                    ImeDiagnostics.Record("receiver-dispatch-exit", flags: kind, origin: origin,
                        metadata: "elapsedMs=" + elapsed + " receiver=" + ImeHealthProbe.Id(this));
            }
        }

        private void ProcessNativeMessage(ref Message message)
        {
            ObserveNavigation(ref message);
            ImeBootstrap.ObserveNativeMessage(this, ref message);
            int kind = message.Msg;
            if (kind == 0x0106 || kind == 0x0107)
            {
                message.Result = IntPtr.Zero;
                return;
            }
            if (kind == 0x0104) return; // Preserve the game's WM_SYSKEYDOWN handling.
            if (handler != null && (kind == 7 || kind == 0x0102 || kind == 0x010d || kind == 0x010e
                || kind == 0x010f || kind == 0x0286 || kind == 0x0051))
            {
                handler(ref message);
                // 게임이 조합을 직접 그리므로 START도 여기서 처리 완료한다.
                // START를 기본 처리에 넘기면 기본 IME 조합창까지 열도록 요청하게 된다.
                // 종료의 자원 정리와 컨텍스트/요청은 기본 Control 경로를 유지한다.
                //
                // Own START as well as text: default START asks the system IME to open
                // its composition window even though the game already renders preedit.
                // Preserve default end cleanup, context and request processing.
                if (kind == 0x0102 || kind == 0x010d || kind == 0x010f || kind == 0x0286)
                {
                    message.Result = IntPtr.Zero;
                    return;
                }
            }
            if (kind == 0x0281)
            {
                IntPtr flags = message.LParam;
                message.LParam = new IntPtr(flags.ToInt64() & ~0x80000000L);
                try { base.WndProc(ref message); }
                finally { message.LParam = flags; }
                return;
            }
            base.WndProc(ref message);
            if (kind == 0x0007 && Focused) // WM_SETFOCUS
            {
                var selected = ImeControlPolicy.TakeDelayedMode(this);
                if (selected.HasValue) NativeIme.CheckKoreanActivation(Handle, selected.Value == ImeMode.Hangul);
            }
            // 영문 레이아웃에서 활성화한 뒤 Win+Space로 한국어로 돌아온 경우도 반각을 유지한다.
            //
            // Keep half-width mode when a receiver activated in English switches to Korean.
            if (kind == 0x0051 && NativeIme.IsKoreanLayout() && ImeMode != ImeMode.Disable)
            {
                int conversion;
                if (NativeIme.TryGetConversion(Handle, out conversion))
                    ImeMode = ImeControlPolicy.HalfWidthMode(conversion);
            }
        }
    }
}
