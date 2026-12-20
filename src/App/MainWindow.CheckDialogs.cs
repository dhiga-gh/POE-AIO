using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PoE2PriceTool.App;

/// <summary>
/// Claude's check runs only: a pop-up made by Dialog() opens off his screen, where the run's main window is (App.xaml.cs puts it at -20000), and never
/// takes the focus - Dillon took a picture of a check run's modifier picker on his screen on 12-06 (17:5x UTC; its words were only in a coder's copy).
/// CLAUDE-CHOICE(check-dialogs-offscreen): in a check run whose window is off screen, every Dialog() opens at the main window's place with
/// WS_EX_NOACTIVATE | IMPLIES: the player's app is unchanged (TestMode only); a check run can no longer pull the game's focus or show on his screen.
/// </summary>
public partial class MainWindow
{
    const int GwlExStyleCheck = -20;
    const long WsExNoActivateCheck = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtrCheck(nint hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtrCheck(nint hWnd, int index, nint value);

    /// <summary>Called by Dialog(): nothing outside a check run whose main window is off screen.</summary>
    void KeepCheckDialogOffScreen(Window win)
    {
        if (!TestMode || Left > -10000) return;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = Left;
        win.Top = Top;
        win.ShowActivated = false;
        win.ShowInTaskbar = false;
        win.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(win).Handle;
            SetWindowLongPtrCheck(handle, GwlExStyleCheck, (nint)((long)GetWindowLongPtrCheck(handle, GwlExStyleCheck) | WsExNoActivateCheck));
        };
    }
}
