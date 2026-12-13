using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// 麦克风录音（0.11.0.1-dev.1）：Win32 waveIn 采集 16 kHz / 16 位 / 单声道 PCM，
/// 直接产出 AIIsland <c>RecognizeSpeechAsync</c> 要求的 WAV 字节。
/// </summary>
/// <remarks>
/// 分工说明：AIIsland 的增强接口只做「转写」（WAV → 文字），录音这一半由 CSP 自己完成。
/// 参数与它的校验严格对齐：0.25~60 秒、16 kHz、16 位、单声道。
/// 非 Windows 宿主（无头测试 / 跨平台）由 <see cref="IsSupported"/> 统一降级，不抛异常。
/// </remarks>
public sealed class WavRecorder : IDisposable
{
    /// <summary>采样率：AIIsland 语音接口固定要求 16 kHz。</summary>
    public const int SampleRate = 16000;

    /// <summary>位深：16 位 PCM。</summary>
    public const int BitsPerSample = 16;

    /// <summary>声道：单声道。</summary>
    public const int Channels = 1;

    /// <summary>录音时长上限（秒）：AIIsland 接口上限 60 秒，超出的部分会被拒收。</summary>
    public const int MaxSeconds = 60;

    /// <summary>每秒 PCM 字节数：16000 × 1 × 2 = 32000。</summary>
    public const int BytesPerSecond = SampleRate * Channels * BitsPerSample / 8;

    /// <summary>录音缓冲上限（字节）：60 秒 × 32000 = 1,920,000（约 1.8 MB）。</summary>
    public const int MaxPcmBytes = BytesPerSecond * MaxSeconds;

    /// <summary>标准 WAV（RIFF/fmt/data）头长度。</summary>
    public const int WavHeaderSize = 44;

    private IntPtr _hWaveIn;
    private IntPtr _pcmBuffer;
    private IntPtr _waveHeader;
    private bool _recording;

    /// <summary>当前系统能否录音（winmm 只在 Windows 上有；其余平台走文字输入）。</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>是否正在录音。</summary>
    public bool IsRecording => _recording;

    /// <summary>已录时长（按实际耗时估算，用于 UI 计时；录音数据以设备回报为准）。</summary>
    public static TimeSpan DurationOfPcm(int pcmBytes) =>
        TimeSpan.FromSeconds((double)Math.Max(0, pcmBytes) / BytesPerSecond);

    /// <summary>
    /// 开始录音。失败返回 false（无设备 / 设备被占用 / 非 Windows）。
    /// </summary>
    public bool Start()
    {
        if (_recording)
        {
            return true;
        }

        if (!IsSupported)
        {
            return false;
        }

        return StartWindows();
    }

    /// <summary>
    /// 停止录音并返回完整 WAV 字节（含 44 字节头）。没有录到任何数据时返回 null。
    /// 重复调用安全。
    /// </summary>
    public byte[]? Stop()
    {
        if (!_recording)
        {
            return null;
        }

        _recording = false;
        var pcm = StopWindows();
        return pcm is { Length: > 0 } ? BuildWav(pcm) : null;
    }

    /// <summary>放弃当前录音（切卡 / 关窗时调用），不产出数据。</summary>
    public void Cancel()
    {
        if (!_recording)
        {
            return;
        }

        _recording = false;
        StopWindows();
    }

    public void Dispose()
    {
        Cancel();
        GC.SuppressFinalize(this);
    }

    #region WAV 封装（纯函数，可在任意平台测试）

    /// <summary>
    /// 给裸 PCM 数据套上标准 44 字节 WAV 头（RIFF/WAVE/fmt /data）。
    /// </summary>
    public static byte[] BuildWav(byte[] pcm)
    {
        var bytesPerSample = BitsPerSample / 8;
        var dataSize = pcm.Length;
        var wav = new byte[WavHeaderSize + dataSize];

        // RIFF chunk
        WriteAscii(wav, 0, "RIFF");
        WriteInt32(wav, 4, 36 + dataSize);       // file size - 8
        WriteAscii(wav, 8, "WAVE");

        // fmt chunk（PCM 固定 16 字节负载）
        WriteAscii(wav, 12, "fmt ");
        WriteInt32(wav, 16, 16);
        WriteInt16(wav, 20, 1);                   // WAVE_FORMAT_PCM
        WriteInt16(wav, 22, Channels);
        WriteInt32(wav, 24, SampleRate);
        WriteInt32(wav, 28, BytesPerSecond);
        WriteInt16(wav, 32, Channels * bytesPerSample); // block align
        WriteInt16(wav, 34, BitsPerSample);

        // data chunk
        WriteAscii(wav, 36, "data");
        WriteInt32(wav, 40, dataSize);

        Buffer.BlockCopy(pcm, 0, wav, WavHeaderSize, dataSize);
        return wav;
    }

    private static void WriteAscii(byte[] buffer, int offset, string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            buffer[offset + i] = (byte)text[i];
        }
    }

    private static void WriteInt32(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    private static void WriteInt16(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
    }

    #endregion

    #region Win32 waveIn（Windows 专属）

    /// <summary>WAVE_MAPPER：交给系统选默认输入设备。</summary>
    private const int WaveMapper = -1;

    /// <summary>CALLBACK_NULL：不用回调，单缓冲轮询模式。</summary>
    private const int CallbackNull = 0;

    /// <summary>MMSYSERR_NOERROR。</summary>
    private const int MmSysErrNoError = 0;

    /// <summary>WAVERR_STILLPLAYING：缓冲还没归还，unprepare 需要重试。</summary>
    private const int WaveErrStillPlaying = 33;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveInGetNumDevs();

    [DllImport("winmm.dll")]
    private static extern int waveInOpen(out IntPtr handle, int deviceId, ref WaveFormatEx format,
        IntPtr callback, IntPtr instance, int flags);

    [DllImport("winmm.dll")]
    private static extern int waveInPrepareHeader(IntPtr handle, IntPtr header, uint headerSize);

    [DllImport("winmm.dll")]
    private static extern int waveInUnprepareHeader(IntPtr handle, IntPtr header, uint headerSize);

    [DllImport("winmm.dll")]
    private static extern int waveInAddBuffer(IntPtr handle, IntPtr header, uint headerSize);

    [DllImport("winmm.dll")]
    private static extern int waveInStart(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveInStop(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveInReset(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveInClose(IntPtr handle);

    [SupportedOSPlatform("windows")]
    private bool StartWindows()
    {
        try
        {
            if (waveInGetNumDevs() <= 0)
            {
                return false; // 没有麦克风
            }

            var format = new WaveFormatEx
            {
                FormatTag = 1,                       // PCM
                Channels = Channels,
                SamplesPerSec = SampleRate,
                AvgBytesPerSec = BytesPerSecond,
                BlockAlign = Channels * BitsPerSample / 8,
                BitsPerSample = BitsPerSample,
                Size = 0
            };

            if (waveInOpen(out _hWaveIn, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, CallbackNull) != MmSysErrNoError)
            {
                _hWaveIn = IntPtr.Zero;
                return false; // 设备被占用 / 驱动异常
            }

            // 单缓冲：一次分配 60 秒的 PCM 空间，录满由 UI 层计时器截停
            _pcmBuffer = Marshal.AllocHGlobal(MaxPcmBytes);
            _waveHeader = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());

            var header = new WaveHdr
            {
                Data = _pcmBuffer,
                BufferLength = (uint)MaxPcmBytes
            };
            Marshal.StructureToPtr(header, _waveHeader, false);

            var headerSize = (uint)Marshal.SizeOf<WaveHdr>();
            if (waveInPrepareHeader(_hWaveIn, _waveHeader, headerSize) != MmSysErrNoError ||
                waveInAddBuffer(_hWaveIn, _waveHeader, headerSize) != MmSysErrNoError ||
                waveInStart(_hWaveIn) != MmSysErrNoError)
            {
                CloseWindows();
                return false;
            }

            _recording = true;
            return true;
        }
        catch
        {
            CloseWindows();
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private byte[]? StopWindows()
    {
        try
        {
            if (_hWaveIn == IntPtr.Zero)
            {
                return null;
            }

            waveInStop(_hWaveIn);
            waveInReset(_hWaveIn); // 把挂起的缓冲标记为完成并归还

            // 缓冲归还可能有毫秒级延迟：STILLPLAYING 时重试最多 200ms
            var headerSize = (uint)Marshal.SizeOf<WaveHdr>();
            for (var i = 0; i < 20; i++)
            {
                if (waveInUnprepareHeader(_hWaveIn, _waveHeader, headerSize) != WaveErrStillPlaying)
                {
                    break;
                }

                Thread.Sleep(10);
            }

            var header = Marshal.PtrToStructure<WaveHdr>(_waveHeader);
            var length = (int)Math.Min(header.BytesRecorded, (uint)MaxPcmBytes);
            byte[]? pcm = null;
            if (length > 0)
            {
                pcm = new byte[length];
                Marshal.Copy(_pcmBuffer, pcm, 0, length);
            }

            CloseWindows();
            return pcm;
        }
        catch
        {
            CloseWindows();
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private void CloseWindows()
    {
        try
        {
            if (_hWaveIn != IntPtr.Zero)
            {
                waveInClose(_hWaveIn);
            }
        }
        catch
        {
            // 设备已经没了：忽略
        }
        finally
        {
            _hWaveIn = IntPtr.Zero;

            if (_waveHeader != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_waveHeader);
                _waveHeader = IntPtr.Zero;
            }

            if (_pcmBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_pcmBuffer);
                _pcmBuffer = IntPtr.Zero;
            }
        }
    }

    #endregion
}
