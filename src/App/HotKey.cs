using System;
using System.Windows.Interop;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.App
{
    /// <summary>Atalho global (RegisterHotKey) recebido por uma janela oculta só de mensagens.</summary>
    public sealed class HotKey : IDisposable
    {
        const int Id = 0x5350;
        readonly HwndSource _src;
        public bool Registered { get; }
        public event Action Pressed;

        public HotKey(uint modifiers, uint vk)
        {
            var p = new HwndSourceParameters("SinaisDoPC.Atalho") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) };
            _src = new HwndSource(p);
            _src.AddHook(WndProc);
            Registered = Win32.RegisterHotKey(_src.Handle, Id, modifiers | Win32.MOD_NOREPEAT, vk);
            if (!Registered) AppLog.Warn("atalho", "RegisterHotKey falhou (código " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + "): o atalho pode estar em uso por outro programa.");
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32.WM_HOTKEY && wParam.ToInt32() == Id) { handled = true; Pressed?.Invoke(); }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (Registered) Win32.UnregisterHotKey(_src.Handle, Id);
            _src.Dispose();
        }
    }
}
