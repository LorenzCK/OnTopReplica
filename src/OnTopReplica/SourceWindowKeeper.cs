using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OnTopReplica {

    /// <summary>
    /// Keeps the cloned source window live when it gets minimized.
    /// DWM thumbnails stop refreshing minimized windows. When the source window is
    /// minimized, this helper restores it without activating it, makes it fully
    /// transparent (layered window, alpha 0) and removes it from the taskbar/Alt-Tab.
    /// DWM keeps composing the window, so the thumbnail keeps refreshing.
    /// The original window state (alpha, ex-style, taskbar tab) is restored when the
    /// thumbnail is unset or the application exits.
    /// </summary>
    class SourceWindowKeeper : IDisposable {

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll")]
        static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll")]
        static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);

        const int GWL_EXSTYLE = -20;
        const long WS_EX_LAYERED = 0x80000;
        const long WS_EX_TOOLWINDOW = 0x80;
        const int SW_SHOWNOACTIVATE = 4;
        const uint LWA_ALPHA = 2;

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
        class CTaskbarList {
        }

        [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
        }

        ITaskbarList _taskbar;
        readonly Timer _timer;
        IntPtr _hwnd = IntPtr.Zero;
        bool _cloaked;
        IntPtr _origExStyle;
        bool _origLayered;
        uint _origKey;
        byte _origAlpha;
        uint _origFlags;

        public SourceWindowKeeper() {
            _timer = new Timer { Interval = 120 };
            _timer.Tick += Timer_Tick;
        }

        static IntPtr GetExStyle(IntPtr hwnd) {
            return (IntPtr.Size == 8)
                ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE)
                : GetWindowLong32(hwnd, GWL_EXSTYLE);
        }

        static IntPtr SetExStyle(IntPtr hwnd, IntPtr style) {
            return (IntPtr.Size == 8)
                ? SetWindowLongPtr64(hwnd, GWL_EXSTYLE, style)
                : SetWindowLong32(hwnd, GWL_EXSTYLE, style);
        }

        /// <summary>
        /// Starts keeping the given source window alive while minimized.
        /// </summary>
        public void SetHandle(IntPtr hwnd) {
            Uncloak();
            _hwnd = hwnd;
            if (_hwnd != IntPtr.Zero) {
                _timer.Start();
                Check();
            }
            else {
                _timer.Stop();
            }
        }

        /// <summary>
        /// Stops keeping the source window (restoring it if it was cloaked).
        /// </summary>
        public void Unset() {
            SetHandle(IntPtr.Zero);
        }

        void Timer_Tick(object sender, EventArgs e) {
            Check();
        }

        void Check() {
            if (_hwnd == IntPtr.Zero)
                return;
            if (!IsWindow(_hwnd)) {
                _timer.Stop();
                return;
            }
            if (_cloaked)
                return;
            if (IsIconic(_hwnd))
                Cloak();
        }

        void Cloak() {
            try {
                IntPtr ex = GetExStyle(_hwnd);
                _origExStyle = ex;
                _origLayered = (ex.ToInt64() & WS_EX_LAYERED) != 0;
                if (_origLayered) {
                    uint key, flags;
                    byte alpha;
                    if (GetLayeredWindowAttributes(_hwnd, out key, out alpha, out flags)) {
                        _origKey = key;
                        _origAlpha = alpha;
                        _origFlags = flags;
                    }
                }

                //Restore from minimized state without activating it
                if (IsIconic(_hwnd)) {
                    ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
                }

                //Make the window fully transparent (still composed by DWM)
                SetExStyle(_hwnd, new IntPtr(ex.ToInt64() | WS_EX_LAYERED));
                if (!SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA)) {
                    SetExStyle(_hwnd, ex);
                    Log.Write("Unable to cloak source window {0}: SetLayeredWindowAttributes failed", _hwnd);
                    return;
                }

                //Remove from Alt-Tab and taskbar, like a minimized window
                SetExStyle(_hwnd, new IntPtr(ex.ToInt64() | WS_EX_LAYERED | WS_EX_TOOLWINDOW));
                TaskbarDeleteTab(_hwnd);

                _cloaked = true;
                Log.Write("Source window {0} cloaked (kept live while minimized)", _hwnd);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to cloak source window", ex);
            }
        }

        void Uncloak() {
            if (!_cloaked)
                return;

            IntPtr hwnd = _hwnd;
            _cloaked = false;
            try {
                if (!IsWindow(hwnd))
                    return;

                SetExStyle(hwnd, _origExStyle);
                if (_origLayered) {
                    SetLayeredWindowAttributes(hwnd, _origKey, _origAlpha, _origFlags);
                }

                TaskbarAddTab(hwnd);
                if (!IsWindowVisible(hwnd)) {
                    ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                }

                Log.Write("Source window {0} uncloaked", hwnd);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to uncloak source window", ex);
            }
        }

        void EnsureTaskbar() {
            if (_taskbar != null)
                return;

            var list = (ITaskbarList)new CTaskbarList();
            list.HrInit();
            _taskbar = list;
        }

        void TaskbarDeleteTab(IntPtr hwnd) {
            try {
                EnsureTaskbar();
                _taskbar.DeleteTab(hwnd);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to delete taskbar tab", ex);
            }
        }

        void TaskbarAddTab(IntPtr hwnd) {
            try {
                if (_taskbar != null)
                    _taskbar.AddTab(hwnd);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to restore taskbar tab", ex);
            }
        }

        public void Dispose() {
            _timer.Stop();
            _timer.Dispose();
            Uncloak();
            _hwnd = IntPtr.Zero;
        }
    }
}
