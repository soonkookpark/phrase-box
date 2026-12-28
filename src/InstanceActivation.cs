using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace QuickPhrase;

// The mutex remains the single-instance authority. The pipe only requests activation;
// it never transports site data or commands that mutate the model.
internal sealed class InstanceActivation : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task listener;
    private readonly Form form;
    private readonly Action restore;

    internal static string PipeName(bool preview)
    {
        string identity = WindowsIdentity.GetCurrent().User!.Value + ":" + Process.GetCurrentProcess().SessionId;
        string scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24];
        return $"QuickPhrase.Activate.{scope}.{(preview ? "Preview" : "Desktop")}";
    }

    public InstanceActivation(Form form, bool preview, Action? restore = null)
    {
        this.form = form;
        this.restore = restore ?? (() => RestoreForm(form));
        listener = Listen(PipeName(preview));
    }

    private async Task Listen(string name)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                using var request = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                request.CancelAfter(2000);
                await pipe.WriteAsync(BitConverter.GetBytes(Environment.ProcessId), request.Token).ConfigureAwait(false);
                var command = new byte[1];
                await pipe.ReadExactlyAsync(command, request.Token).ConfigureAwait(false);
                if (command[0] != 1) continue;
                if (!form.IsDisposed && !form.Disposing)
                    form.BeginInvoke(restore);
                await pipe.WriteAsync(new byte[] { 1 }, request.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { if (!stop.IsCancellationRequested) await Task.Delay(50, stop.Token).ConfigureAwait(false); }
            catch (InvalidOperationException) { if (form.IsDisposed || form.Disposing) return; }
        }
    }

    public static bool NotifyExisting(bool preview)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 4000)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", PipeName(preview), PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.Connect(150);
                using var timeout = new CancellationTokenSource(1000);
                var pid = new byte[4];
                pipe.ReadExactlyAsync(pid, timeout.Token).AsTask().GetAwaiter().GetResult();
                AllowSetForegroundWindow(BitConverter.ToInt32(pid));
                pipe.WriteAsync(new byte[] { 1 }, timeout.Token).AsTask().GetAwaiter().GetResult();
                var ack = new byte[1];
                pipe.ReadExactlyAsync(ack, timeout.Token).AsTask().GetAwaiter().GetResult();
                return ack[0] == 1;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                // An already-running pre-upgrade binary has no pipe. Restore its
                // existing window without terminating it or losing pending input.
                if (!preview && TryRestoreLegacy()) return true;
                Thread.Sleep(50);
            }
        }
        return false;
    }

    internal static void RestoreForm(Form owner)
    {
        if (owner.IsDisposed || owner.Disposing) return;
        owner.ShowInTaskbar = true;
        owner.Show();
        RestoreWindow(owner.Handle);
        // A disabled owner can have a modal error/confirmation open. Bring that
        // dialog forward instead of enabling or closing the owner.
        Form target = owner;
        while (target.OwnedForms.LastOrDefault(f => !f.IsDisposed && f.Visible) is { } child) target = child;
        IntPtr popup = GetLastActivePopup(owner.Handle);
        if (popup != owner.Handle && IsWindowVisible(popup) && Form.FromHandle(popup) is Form modal)
            target = modal;
        if (target != owner) RestoreWindow(target.Handle);
        target.BringToFront();
        target.Activate();
    }

    internal static bool TryRestoreLegacy(IEnumerable<Process>? candidates = null)
    {
        string? root = FindProjectRoot();
        if (root is null) return false;
        string user = WindowsIdentity.GetCurrent().User!.Value;
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var process in candidates ?? Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.SessionId != session) continue;
                    if (process.ProcessName != "QuickPhrase") continue;
                    string? path = process.MainModule?.FileName;
                    if (path is null || !Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!OpenProcessToken(process.Handle, 8, out var token)) continue;
                    try { using var identity = new WindowsIdentity(token); if (identity.User?.Value != user) continue; }
                    finally { CloseHandle(token); }
                    IntPtr window = IntPtr.Zero;
                    EnumWindows((handle, _) =>
                    {
                        GetWindowThreadProcessId(handle, out uint pid);
                        // ShowInTaskbar=false gives WinForms a hidden native owner;
                        // the exact main-window title still identifies that window.
                        if (pid != process.Id) return true;
                        var title = new StringBuilder(256);
                        GetWindowText(handle, title, title.Capacity);
                        if (title.ToString() is not ("문구보관함")) return true;
                        window = handle;
                        return false;
                    }, IntPtr.Zero);
                    if (window == IntPtr.Zero) continue;
                    AllowSetForegroundWindow(process.Id);
                    RestoreWindow(window, asynchronous: true);
                    IntPtr popup = GetLastActivePopup(window);
                    if (popup != window && IsWindowVisible(popup)) RestoreWindow(popup, asynchronous: true);
                    return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { }
            }
        }
        return false;
    }

    private static string? FindProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "src", "QuickPhrase.csproj")))
                return Path.TrimEndingDirectorySeparator(directory.FullName) + Path.DirectorySeparatorChar;
        return null;
    }

    private static void RestoreWindow(IntPtr handle, bool asynchronous = false)
    {
        int command = IsIconic(handle) ? 9 : 5; // SW_RESTORE / SW_SHOW
        if (asynchronous) ShowWindowAsync(handle, command);
        else ShowWindow(handle, command);
        SetForegroundWindow(handle);
    }

    public void Dispose()
    {
        stop.Cancel();
        try { listener.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        stop.Dispose();
    }

    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maximum);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}

