using System.Runtime.InteropServices;

namespace WinMacShell.Core.Services;

/// <summary>
/// Lightweight GPU 3D utilization reader backed by Windows native PDH counters
/// (\GPU Engine(*engtype_3D)\Utilization Percentage). Works across NVIDIA, AMD, and Intel
/// GPUs without spawning external processes.
/// </summary>
public sealed class GpuUsageMonitor : IDisposable
{
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhCstatusValidData = 0x00000000;
    private const uint PdhCstatusNewData = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValue
    {
        public uint CStatus;
        private uint _padding;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItemW
    {
        public IntPtr SzName;
        public PdhFmtCounterValue FmtValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr hCounter,
        uint dwFormat,
        ref uint lpdwBufferSize,
        out uint lpdwBufferCount,
        IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr hQuery);

    private readonly object _lock = new();
    private IntPtr _query = IntPtr.Zero;
    private IntPtr _counter = IntPtr.Zero;
    private IntPtr _buffer = IntPtr.Zero;
    private uint _bufferSize;
    private bool _primed;
    private bool _unavailable;
    private bool _disposed;
    private readonly Dictionary<string, double> _perAdapterTotals = new(StringComparer.OrdinalIgnoreCase);

    public int LastUsagePercent { get; private set; }
    public bool IsAvailable => !_unavailable;

    public int SampleUsagePercent()
    {
        lock (_lock)
        {
            if (_disposed || _unavailable)
            {
                return LastUsagePercent;
            }

            try
            {
                if (!EnsureInitialized())
                {
                    _unavailable = true;
                    return 0;
                }

                uint status = PdhCollectQueryData(_query);
                if (status != 0)
                {
                    return LastUsagePercent;
                }

                if (!_primed)
                {
                    // PDH rate counters require two samples before returning meaningful values.
                    _primed = true;
                    return 0;
                }

                uint requiredSize = _bufferSize;
                status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref requiredSize, out uint itemCount, _buffer);
                if (status == PdhMoreData || (_buffer == IntPtr.Zero && requiredSize > 0))
                {
                    if (_buffer != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(_buffer);
                        _buffer = IntPtr.Zero;
                    }

                    // Add a small headroom so minor process churn does not trigger repeated reallocs.
                    _bufferSize = requiredSize + 4096;
                    _buffer = Marshal.AllocHGlobal((int)_bufferSize);
                    requiredSize = _bufferSize;
                    status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref requiredSize, out itemCount, _buffer);
                }

                if (status != 0 || itemCount == 0 || _buffer == IntPtr.Zero)
                {
                    return LastUsagePercent;
                }

                _perAdapterTotals.Clear();
                int itemSize = Marshal.SizeOf<PdhFmtCounterValueItemW>();
                IntPtr current = _buffer;

                for (uint i = 0; i < itemCount; i++)
                {
                    var item = Marshal.PtrToStructure<PdhFmtCounterValueItemW>(current);
                    current = IntPtr.Add(current, itemSize);

                    uint cStatus = item.FmtValue.CStatus;
                    if (cStatus != PdhCstatusValidData && cStatus != PdhCstatusNewData)
                    {
                        continue;
                    }

                    double value = item.FmtValue.DoubleValue;
                    if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value))
                    {
                        continue;
                    }

                    string adapterKey = ExtractAdapterKey(item.SzName);
                    if (_perAdapterTotals.TryGetValue(adapterKey, out double existing))
                    {
                        _perAdapterTotals[adapterKey] = existing + value;
                    }
                    else
                    {
                        _perAdapterTotals[adapterKey] = value;
                    }
                }

                double maxAdapterUtil = 0;
                foreach (double total in _perAdapterTotals.Values)
                {
                    if (total > maxAdapterUtil)
                    {
                        maxAdapterUtil = total;
                    }
                }

                int percent = (int)Math.Clamp(Math.Round(maxAdapterUtil), 0, 100);
                LastUsagePercent = percent;
                return percent;
            }
            catch
            {
                return LastUsagePercent;
            }
        }
    }

    private bool EnsureInitialized()
    {
        if (_query != IntPtr.Zero && _counter != IntPtr.Zero)
        {
            return true;
        }

        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0 || _query == IntPtr.Zero)
        {
            return false;
        }

        if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _counter) != 0 ||
            _counter == IntPtr.Zero)
        {
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            return false;
        }

        return true;
    }

    private static string ExtractAdapterKey(IntPtr namePtr)
    {
        if (namePtr == IntPtr.Zero)
        {
            return "default";
        }

        string? name = Marshal.PtrToStringUni(namePtr);
        if (string.IsNullOrEmpty(name))
        {
            return "default";
        }

        int luidIdx = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        if (luidIdx < 0)
        {
            return "default";
        }

        int physIdx = name.IndexOf("_phys_", luidIdx, StringComparison.OrdinalIgnoreCase);
        if (physIdx > luidIdx)
        {
            return name.Substring(luidIdx, physIdx - luidIdx);
        }

        return name.Substring(luidIdx, Math.Min(26, name.Length - luidIdx));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;

            if (_buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                _bufferSize = 0;
            }

            if (_query != IntPtr.Zero)
            {
                PdhCloseQuery(_query);
                _query = IntPtr.Zero;
                _counter = IntPtr.Zero;
            }
        }
    }
}
