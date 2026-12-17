using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace OnTopReplica {

    /// <summary>
    /// Windows Graphics Capture backend using the MIT-licensed wgcapture native core
    /// (wgc_core.dll). WGC can capture windows that have no DWM redirection surface
    /// (e.g. Chrome/Electron windows with WS_EX_NOREDIRECTIONBITMAP, whose DWM
    /// thumbnail stays black) and hardware accelerated content.
    /// </summary>
    class WgcCapture : IDisposable {

        [DllImport("wgc_core.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int wgc_api_version();
        [DllImport("wgc_core.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int wgc_is_supported();
        [DllImport("wgc_core.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int wgc_session_create(IntPtr hwnd, int flags, out IntPtr session);
        [DllImport("wgc_core.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern void wgc_session_destroy(IntPtr session);
        [DllImport("wgc_core.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int wgc_session_grab_into(IntPtr session, IntPtr buffer, UIntPtr size,
            out int width, out int height, int timeoutMs, int flags);
        [DllImport("wgc_core.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr wgc_status_string(int status);

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        const int OK = 0;
        const int ERR_TIMEOUT = -3;
        const int ERR_INVALID_WINDOW = -7;
        const int ERR_MINIMIZED = -8;
        const int ERR_WINDOW_CLOSED = -9;
        const int ERR_BUFFER_TOO_SMALL = -11;
        const int GRAB_TIMEOUT_MS = 250;

        IntPtr _hwnd;
        IntPtr _session = IntPtr.Zero;
        Thread _thread;
        volatile bool _stop;
        bool _disposed;

        readonly object _lock = new object();
        byte[] _frame;
        int _frameWidth;
        int _frameHeight;
        long _seq;

        public static bool IsSupported {
            get {
                try {
                    return wgc_is_supported() != 0;
                }
                catch {
                    return false;
                }
            }
        }

        public WgcCapture(IntPtr hwnd) {
            _hwnd = hwnd;
            IntPtr session;
            int rc = wgc_session_create(hwnd, 0, out session);
            if (rc != OK)
                return;

            _session = session;
            _thread = new Thread(Worker) {
                IsBackground = true,
                Name = "OnTopReplica WGC capture"
            };
            _thread.Start();
        }

        public bool IsValid {
            get { return _thread != null; }
        }

        public long Seq {
            get { lock (_lock) { return _seq; } }
        }

        public int FrameWidth {
            get { lock (_lock) { return _frameWidth; } }
        }

        public int FrameHeight {
            get { lock (_lock) { return _frameHeight; } }
        }

        void Worker() {
            byte[] buffer = new byte[0];
            GCHandle pin = default(GCHandle);
            try {
                while (!_stop) {
                    if (!IsWindow(_hwnd))
                        break;

                    if (_session == IntPtr.Zero) {
                        IntPtr session;
                        if (wgc_session_create(_hwnd, 0, out session) != OK) {
                            Thread.Sleep(120);
                            continue;
                        }
                        _session = session;
                    }

                    int width = 0;
                    int height = 0;
                    int rc;

                    //Grab until we get a full frame (buffer may need to grow first)
                    while (true) {
                        IntPtr ptr = buffer.Length > 0 ? pin.AddrOfPinnedObject() : IntPtr.Zero;
                        rc = wgc_session_grab_into(_session, ptr, (UIntPtr)buffer.Length,
                            out width, out height, GRAB_TIMEOUT_MS, 0);

                        if (rc == ERR_BUFFER_TOO_SMALL) {
                            if (pin.IsAllocated)
                                pin.Free();

                            long size = (long)width * height * 4;
                            if (size < 64 * 1024)
                                size = 64 * 1024;
                            buffer = new byte[size];
                            pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                            if (_stop)
                                break;
                            continue;
                        }
                        break;
                    }

                    if (_stop)
                        break;

                    if (rc == OK) {
                        lock (_lock) {
                            int bytes = width * height * 4;
                            if (_frame == null || _frame.Length < bytes)
                                _frame = new byte[bytes];
                            Buffer.BlockCopy(buffer, 0, _frame, 0, bytes);
                            _frameWidth = width;
                            _frameHeight = height;
                            _seq++;
                        }
                    }
                    else if (rc == ERR_MINIMIZED || rc == ERR_INVALID_WINDOW || rc == ERR_WINDOW_CLOSED) {
                        //Source minimized or window gone: drop the session and retry later
                        DestroySession();
                        Thread.Sleep(100);
                    }
                    else if (rc != ERR_TIMEOUT) {
                        //Unknown/device error: recreate session after a short pause
                        DestroySession();
                        Thread.Sleep(200);
                    }
                }
            }
            catch {
                //Capture thread must never take the process down
            }
            finally {
                if (pin.IsAllocated)
                    pin.Free();
                DestroySession();
            }
        }

        void DestroySession() {
            IntPtr session = _session;
            _session = IntPtr.Zero;
            if (session != IntPtr.Zero) {
                try { wgc_session_destroy(session); } catch { }
            }
        }

        /// <summary>
        /// Copies the latest BGRA frame into the given 32bpp bitmap (sized to FrameWidth x FrameHeight).
        /// </summary>
        public void CopyLatestTo(Bitmap bitmap) {
            lock (_lock) {
                if (_frame == null || _frameWidth <= 0 || _frameHeight <= 0)
                    return;

                int w = _frameWidth;
                int h = _frameHeight;
                var rect = new Rectangle(0, 0, w, h);
                BitmapData data = bitmap.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try {
                    int rowBytes = w * 4;
                    if (data.Stride == rowBytes) {
                        Marshal.Copy(_frame, 0, data.Scan0, rowBytes * h);
                    }
                    else {
                        for (int y = 0; y < h; y++) {
                            Marshal.Copy(_frame, y * rowBytes, IntPtr.Add(data.Scan0, y * data.Stride), rowBytes);
                        }
                    }
                }
                finally {
                    bitmap.UnlockBits(data);
                }
            }
        }

        /// <summary>
        /// Computes the client area of a window inside a WGC frame (frames include the whole window).
        /// </summary>
        public static Rectangle GetClientAreaInFrame(IntPtr hwnd, int frameWidth, int frameHeight) {
            try {
                RECT win;
                RECT client;
                if (!GetWindowRect(hwnd, out win) || !GetClientRect(hwnd, out client))
                    return new Rectangle(0, 0, frameWidth, frameHeight);

                POINT origin = new POINT();
                if (!ClientToScreen(hwnd, ref origin))
                    return new Rectangle(0, 0, frameWidth, frameHeight);

                int winWidth = win.Right - win.Left;
                int winHeight = win.Bottom - win.Top;
                if (winWidth <= 0 || winHeight <= 0)
                    return new Rectangle(0, 0, frameWidth, frameHeight);

                double scaleX = (double)frameWidth / winWidth;
                double scaleY = (double)frameHeight / winHeight;

                int x = (int)Math.Round((origin.X - win.Left) * scaleX);
                int y = (int)Math.Round((origin.Y - win.Top) * scaleY);
                int w = (int)Math.Round((client.Right - client.Left) * scaleX);
                int h = (int)Math.Round((client.Bottom - client.Top) * scaleY);

                var rect = Rectangle.Intersect(new Rectangle(0, 0, frameWidth, frameHeight), new Rectangle(x, y, w, h));
                return rect.Width > 0 && rect.Height > 0 ? rect : new Rectangle(0, 0, frameWidth, frameHeight);
            }
            catch {
                return new Rectangle(0, 0, frameWidth, frameHeight);
            }
        }

        public void Dispose() {
            if (_disposed)
                return;
            _disposed = true;
            _stop = true;
            try {
                if (_thread != null) {
                    if (!_thread.Join(1200)) {
                        //Background thread; let it finish on its own (capture session cleaned in finally)
                    }
                    _thread = null;
                }
            }
            catch { }
        }
    }
}
