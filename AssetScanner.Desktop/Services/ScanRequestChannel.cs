using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AssetScanner.Desktop.Services;

/// <summary>起動方法。--tray はトレイに格納して起動、--scan &lt;パス&gt; は起動してすぐスキャンする。</summary>
public sealed record LaunchRequest(bool StartInTray, string? ScanPath)
{
    public const string TrayOption = "--tray";
    public const string ScanOption = "--scan";

    public static LaunchRequest Parse(string[]? args)
    {
        args ??= Array.Empty<string>();
        string? path = null;
        var index = Array.IndexOf(args, ScanOption);
        if (index >= 0 && index + 1 < args.Length && !string.IsNullOrWhiteSpace(args[index + 1]))
        {
            try
            {
                path = Path.GetFullPath(args[index + 1]);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // パスとして解釈できない場合は、スキャンせずに画面だけ開く
            }
        }
        return new LaunchRequest(path is null && Array.IndexOf(args, TrayOption) >= 0, path);
    }
}

/// <summary>
/// 起動中の AssetScanner に、後から起動したプロセスの要求（画面を開く・スキャンする）を渡す。
/// 名前付きパイプを使い、同じユーザーの同じログオンセッションの間だけで通信する。
/// </summary>
public sealed class ScanRequestChannel : IDisposable
{
    private const int TimeoutMs = 5000;
    private const int MaxMessageBytes = 256 * 1024;

    private readonly string _pipeName;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();

    private ScanRequestChannel(string pipeName, Mutex mutex)
    {
        _pipeName = pipeName;
        _mutex = mutex;
    }

    private static string DefaultName()
    {
        using var process = Process.GetCurrentProcess();
        return $"AssetScanner-{process.SessionId}-{Environment.UserName}";
    }

    /// <summary>
    /// 最初に起動したプロセスなら受信用のインスタンスを返す。すでに起動していれば null を返す。
    /// </summary>
    public static ScanRequestChannel? TryAcquire(string? name = null)
    {
        name ??= DefaultName();
        try
        {
            var mutex = new Mutex(false, name.Replace('\\', '_'), out var createdNew);
            if (createdNew)
                return new ScanRequestChannel(name, mutex);
            mutex.Dispose();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // 管理者権限で起動中の AssetScanner があるときなど。起動済みとして扱う
        }
        return null;
    }

    /// <summary>起動中の AssetScanner に要求を渡す。相手が受け取ったら true を返す。</summary>
    public static bool TrySend(LaunchRequest request, string? name = null)
    {
        name ??= DefaultName();
        using var timeout = new CancellationTokenSource(TimeoutMs);
        while (true)
        {
            try
            {
                if (SendAsync(request, name, timeout.Token).GetAwaiter().GetResult())
                    return true;
            }
            catch (IOException)
            {
                // 相手が別の要求を処理し終えた直後は切断されることがある。時間内は再送する
            }
            catch (Exception ex) when (ex is TimeoutException or UnauthorizedAccessException or OperationCanceledException)
            {
                return false;
            }

            if (timeout.Token.WaitHandle.WaitOne(50))
                return false;
        }
    }

    private static async Task<bool> SendAsync(LaunchRequest request, string name, CancellationToken ct)
    {
        await using var pipe = new NamedPipeClientStream(
            ".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(TimeoutMs, ct).ConfigureAwait(false);

        // 起動中の AssetScanner がウィンドウを前面に出せるように、前面表示の権限を譲る
        if (OperatingSystem.IsWindows())
            AllowSetForegroundWindow(AnyProcess);

        var body = JsonSerializer.SerializeToUtf8Bytes(request);
        await pipe.WriteAsync(BitConverter.GetBytes(body.Length), ct).ConfigureAwait(false);
        await pipe.WriteAsync(body, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);

        var ack = new byte[1];
        return await pipe.ReadAsync(ack, ct).ConfigureAwait(false) == 1;
    }

    /// <summary>要求の受信を始める。received はバックグラウンドスレッドで呼ばれる。</summary>
    public void Start(Action<LaunchRequest> received) => _ = Task.Run(() => ListenAsync(received));

    private async Task ListenAsync(Action<LaunchRequest> received)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);

                // 途中で止まった相手に占有され続けないようにする
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(TimeoutMs);

                var header = new byte[sizeof(int)];
                await pipe.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                var length = BitConverter.ToInt32(header);
                if (length is <= 0 or > MaxMessageBytes)
                    continue;

                var body = new byte[length];
                await pipe.ReadExactlyAsync(body, timeout.Token).ConfigureAwait(false);
                var request = JsonSerializer.Deserialize<LaunchRequest>(Encoding.UTF8.GetString(body));
                if (request is null)
                    continue;

                received(request);
                await pipe.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
                await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // 壊れた要求や切断は無視して、次の要求を待つ
                try
                {
                    await Task.Delay(100, _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        // 終了時に複数の経路から呼ばれるため、何度呼んでもよい
        if (!_stop.IsCancellationRequested)
            _stop.Cancel();
        _mutex.Dispose();
    }

    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
