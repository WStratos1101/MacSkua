using Skua.Core.Interfaces;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

public class SoundService : ISoundService
{
    public void Beep()
    {
        if (OperatingSystem.IsMacOS())
        {
            PlayMacSystemSound("/System/Library/Sounds/Ping.aiff");
            return;
        }
        Console.Beep();
    }

    public void Beep(int frequency, int duration)
    {
        if (OperatingSystem.IsMacOS())
        {
            int clampedFreq = Math.Clamp(frequency, 80, 12000);
            int clampedMs = Math.Clamp(duration, 40, 3000);
            PlayMacToneAsync(clampedFreq, clampedMs);
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.Beep();
            return;
        }

        if (frequency < 37)
            frequency = 37;
        else if (frequency > 32767)
            frequency = 32767;

        Console.Beep(frequency, duration);
    }

    private static void PlayMacSystemSound(string soundPath)
    {
        if (!File.Exists(soundPath))
        {
            Console.Beep();
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                using Process? proc = Process.Start(new ProcessStartInfo("/usr/bin/afplay")
                {
                    ArgumentList = { soundPath },
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                proc?.WaitForExit(3000);
            }
            catch { }
        });
    }

    private static void PlayMacToneAsync(int frequencyHz, int durationMs)
    {
        _ = Task.Run(() =>
        {
            string tempWav = Path.Combine(Path.GetTempPath(), $"macskua_beep_{Guid.NewGuid():N}.wav");
            try
            {
                WriteSineWav(tempWav, frequencyHz, durationMs);
                using Process? proc = Process.Start(new ProcessStartInfo("/usr/bin/afplay")
                {
                    ArgumentList = { tempWav },
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                proc?.WaitForExit(durationMs + 2000);
            }
            catch { }
            finally
            {
                try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
            }
        });
    }

    private static void WriteSineWav(string path, int frequencyHz, int durationMs)
    {
        const int sampleRate = 22050;
        int numSamples = Math.Max(1, (int)(sampleRate * (durationMs / 1000.0)));
        int fadeSamples = Math.Min(numSamples / 4, sampleRate / 200); // ~5ms anti-click envelope
        int dataSize = numSamples * 2;

        using FileStream fs = new(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using BinaryWriter bw = new(fs);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataSize);

        double phaseStep = 2.0 * Math.PI * frequencyHz / sampleRate;
        const double amplitude = 0.25 * short.MaxValue;
        for (int i = 0; i < numSamples; i++)
        {
            double env = 1.0;
            if (fadeSamples > 0)
            {
                if (i < fadeSamples)
                    env = (double)i / fadeSamples;
                else if (i > numSamples - fadeSamples)
                    env = (double)(numSamples - i) / fadeSamples;
            }
            short sample = (short)(Math.Sin(i * phaseStep) * amplitude * env);
            bw.Write(sample);
        }
    }
}
