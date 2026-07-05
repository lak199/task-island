using NAudio.Wave;
using System;
using System.IO;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 危险告警音效服务（V20 新增）
/// · 检测到端口扫描等安全威胁时播放短促危险音
/// · 时长 350ms，下行双音调（高→低），警示感强但不刺耳
/// · 与唤醒音效区分：唤醒=上行愉悦，告警=下行紧迫
/// </summary>
public class AlertSoundService
{
    private static AlertSoundService? _instance;
    public static AlertSoundService Instance => _instance ??= new AlertSoundService();

    private WaveOutEvent? _waveOut;
    private bool _isPlaying;

    private AlertSoundService() { }

    /// <summary>播放端口扫描/安全威胁告警音</summary>
    public void PlayAlertSound()
    {
        if (_isPlaying) return;

        Task.Run(() =>
        {
            try
            {
                _isPlaying = true;

                var sampleRate = 44100;
                var durationMs = 350; // 350ms 短促告警音
                var samples = (int)(sampleRate * durationMs / 1000.0);

                var waveFormat = new WaveFormat(sampleRate, 16, 1);
                var buffer = new byte[samples * 2];

                GenerateAlertTone(buffer, samples, sampleRate);

                var memoryStream = new MemoryStream(buffer);
                var waveStream = new RawSourceWaveStream(memoryStream, waveFormat);

                _waveOut = new WaveOutEvent();
                _waveOut.Init(waveStream);
                _waveOut.PlaybackStopped += (_, _) =>
                {
                    _isPlaying = false;
                    waveStream.Dispose();
                    memoryStream.Dispose();
                    _waveOut?.Dispose();
                    _waveOut = null;
                };
                _waveOut.Play();
            }
            catch (Exception ex)
            {
                _isPlaying = false;
                Console.WriteLine($"[AlertSound] 播放失败：{ex.Message}");
            }
        });
    }

    /// <summary>生成告警音：先 1200Hz 持续 80ms，再 700Hz 持续 270ms（快速下行双音，警示感强）</summary>
    private void GenerateAlertTone(byte[] buffer, int samples, int sampleRate)
    {
        int firstPartSamples = (int)(sampleRate * 0.08); // 80ms 高频
        double twoPi = 2.0 * Math.PI;
        double attackDecay = 0.0;

        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / sampleRate;

            // 第一段：1200Hz（高频，紧迫）
            // 第二段：700Hz（中频，警示）
            double freq;
            double envelope;
            if (i < firstPartSamples)
            {
                freq = 1200.0;
                // 短暂上升 + 保持
                envelope = Math.Min(1.0, t / 0.01) * 0.85;
            }
            else
            {
                freq = 700.0;
                // 较慢的衰减
                double t2 = (double)(i - firstPartSamples) / sampleRate;
                envelope = Math.Max(0.0, 0.85 - t2 / 0.27) * 0.95;
            }

            // 加入轻微的二次谐波让音色更饱满
            double sample = Math.Sin(twoPi * freq * t) * 0.7
                          + Math.Sin(twoPi * freq * 2 * t) * 0.15
                          + Math.Sin(twoPi * freq * 3 * t) * 0.05;

            sample *= envelope;

            // 16 位 PCM
            short pcm = (short)(sample * short.MaxValue);
            buffer[i * 2] = (byte)(pcm & 0xFF);
            buffer[i * 2 + 1] = (byte)((pcm >> 8) & 0xFF);
        }
    }
}
