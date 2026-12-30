using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace Optimizer.Native;

public sealed class FrameMonitorNative : IDisposable
{
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int DxgiPresentStart = 42;
    private const int D3D9PresentStart = 1;

    private readonly object _gate = new();
    private readonly List<double> _timestampsMs = [];
    private TraceEventSession? _session;
    private Thread? _thread;
    private int _targetPid;
    private bool _disposed;

    public string? LastError { get; private set; }
    public bool IsRunning => _thread?.IsAlive == true;

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        try
        {
            var sessionName = "O7OptimizerFrames-" + Environment.ProcessId;
            _session = new TraceEventSession(sessionName) { StopOnDispose = true };
            _session.EnableProvider(DxgiProvider, TraceEventLevel.Informational);
            _session.EnableProvider(D3D9Provider, TraceEventLevel.Informational);
            _session.Source.AllEvents += OnEvent;
            _thread = new Thread(() =>
            {
                try
                {
                    _session.Source.Process();
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                }
            })
            {
                IsBackground = true,
                Name = "O7 frame monitor"
            };
            _thread.Start();
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            DisposeSession();
        }
    }

    public void SetTargetPid(int processId)
    {
        lock (_gate)
        {
            _targetPid = processId;
            _timestampsMs.Clear();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _timestampsMs.Clear();
        }
    }

    public IReadOnlyList<double> SnapshotTimestamps()
    {
        lock (_gate)
        {
            return _timestampsMs.ToArray();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeSession();
    }

    private void OnEvent(TraceEvent data)
    {
        var present = (data.ProviderGuid == DxgiProvider && (int)data.ID == DxgiPresentStart) ||
                      (data.ProviderGuid == D3D9Provider && (int)data.ID == D3D9PresentStart);
        if (!present)
        {
            return;
        }

        lock (_gate)
        {
            if (_targetPid != 0 && data.ProcessID != _targetPid)
            {
                return;
            }

            _timestampsMs.Add(data.TimeStampRelativeMSec);
        }
    }

    private void DisposeSession()
    {
        try
        {
            _session?.Dispose();
        }
        catch
        {
            // The ETW session may already have stopped.
        }

        _session = null;
        _thread = null;
    }
}
