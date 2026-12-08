using NAudio.Dsp;
using NAudio.Wave;

namespace LiquidNotch.Services;

// Audio visualizer: tangkap suara sistem (WASAPI loopback), FFT, bagi jadi beberapa bar
public sealed class CavaService : IDisposable
{
    public const int Bars = 8;

    // set from settings.json at startup
    public static double FMin = 60, FMax = 12000;
    public static double FloorDb = -70;
    public static double RangeDb = 55;
    public static double TiltDbPerBar = 1.5;

    const int N = 1024, M = 10;             // 2^10 = 1024 sampel per FFT

    readonly Complex[] _buf = new Complex[N];
    readonly float[] _win = new float[N];
    readonly float[] _levels = new float[Bars];
    readonly object _lock = new();
    WasapiLoopbackCapture? _cap;
    int _pos;
    long _lastData;

    public CavaService()
    {
        for (int i = 0; i < N; i++)
            _win[i] = (float)(0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (N - 1)));
    }

    public void Start()
    {
        if (_cap != null) return;
        try
        {
            _cap = new WasapiLoopbackCapture();
            _cap.DataAvailable += OnData;
            _cap.StartRecording();
        }
        catch { Stop(); }
    }

    public void Stop()
    {
        var c = _cap;
        _cap = null;
        if (c is null) return;
        try { c.DataAvailable -= OnData; c.StopRecording(); c.Dispose(); } catch { }
        lock (_lock) Array.Clear(_levels);
        _pos = 0;
    }

    public void GetLevels(float[] dst)
    {
        lock (_lock)
        {
            // loopback kadang berhenti kirim data pas hening, jadi bar diturunin pelan-pelan
            bool stale = Environment.TickCount64 - _lastData > 120;
            for (int i = 0; i < Bars; i++)
            {
                if (stale) _levels[i] *= 0.85f;
                dst[i] = _levels[i];
            }
        }
    }

    void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiLoopbackCapture cap) return;
        var fmt = cap.WaveFormat;
        int ch = fmt.Channels;
        int bytes = fmt.BitsPerSample / 8;
        int frame = bytes * ch;

        for (int off = 0; off + frame <= e.BytesRecorded; off += frame)
        {
            float sum = 0;
            for (int c = 0; c < ch; c++)
                sum += fmt.BitsPerSample == 32
                    ? BitConverter.ToSingle(e.Buffer, off + c * 4)
                    : BitConverter.ToInt16(e.Buffer, off + c * 2) / 32768f;

            _buf[_pos].X = sum / ch * _win[_pos];
            _buf[_pos].Y = 0;
            if (++_pos == N) { _pos = 0; Process(fmt.SampleRate); }
        }
    }

    void Process(int rate)
    {
        FastFourierTransform.FFT(true, M, _buf);
        double binHz = (double)rate / N;

        lock (_lock)
        {
            for (int b = 0; b < Bars; b++)
            {
                double f0 = FMin * Math.Pow(FMax / FMin, (double)b / Bars);
                double f1 = FMin * Math.Pow(FMax / FMin, (double)(b + 1) / Bars);
                int i0 = Math.Max(1, (int)(f0 / binHz));
                int i1 = Math.Min(N / 2 - 1, Math.Max(i0, (int)(f1 / binHz)));

                double peak = 0;
                for (int i = i0; i <= i1; i++)
                {
                    double mag = Math.Sqrt(_buf[i].X * _buf[i].X + _buf[i].Y * _buf[i].Y);
                    if (mag > peak) peak = mag;
                }

                double db = 20 * Math.Log10(peak + 1e-9) + b * TiltDbPerBar;
                float nv = (float)Math.Clamp((db - FloorDb) / RangeDb, 0, 1);
                float old = _levels[b];
                _levels[b] = nv > old ? old + (nv - old) * 0.7f : old * 0.88f + nv * 0.12f;
            }
            _lastData = Environment.TickCount64;
        }
    }

    public void Dispose() => Stop();
}