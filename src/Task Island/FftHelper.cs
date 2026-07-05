using System;
using System.Numerics;

namespace TaskIsland;

/// <summary>
/// 轻量级 FFT 辅助类，用于实时音频可视化。
/// · 使用 Cooley-Tukey 迭代算法，仅支持 2 的幂次长度。
/// · 输入为实数样本，输出为各频率分量的幅度（已归一化）。
/// </summary>
public static class FftHelper
{
    /// <summary>对实数样本执行 FFT，返回前半部分频率幅度（0~Nyquist）</summary>
    public static float[] ComputeMagnitudes(float[] samples)
    {
        var n = samples.Length;
        if (n <= 0 || (n & (n - 1)) != 0)
            throw new ArgumentException("FFT 长度必须是 2 的幂", nameof(samples));

        // 复制到复数数组
        var buffer = new Complex[n];
        for (int i = 0; i < n; i++)
            buffer[i] = new Complex(samples[i], 0);

        // 位反转置换
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
                (buffer[i], buffer[j]) = (buffer[j], buffer[i]);

            int bit = n >> 1;
            while (j >= bit && bit > 0)
            {
                j -= bit;
                bit >>= 1;
            }
            j += bit;
        }

        // 蝶形运算
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len;
            var wlen = new Complex(Math.Cos(angle), Math.Sin(angle));
            for (int i = 0; i < n; i += len)
            {
                var w = Complex.One;
                for (int k = 0; k < len / 2; k++)
                {
                    var u = buffer[i + k];
                    var v = buffer[i + k + len / 2] * w;
                    buffer[i + k] = u + v;
                    buffer[i + k + len / 2] = u - v;
                    w *= wlen;
                }
            }
        }

        // 计算前半部分幅度并归一化
        var half = n / 2;
        var magnitudes = new float[half];
        for (int i = 0; i < half; i++)
        {
            magnitudes[i] = (float)buffer[i].Magnitude / n;
        }

        return magnitudes;
    }
}
