using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// Procedural audio, generated at runtime (no audio assets). Engine: low-passed brown noise plus a
/// sub-bass hum; loudness and low-frequency weight follow total thrust and ambient pressure.
/// One-shots (ignition thump, staging pyro, explosion) are synthesised once into AudioStreamWav.
/// </summary>
public partial class SoundBank : Node
{
    public enum Kind { Ignite, Stage, Explode }
    const int Rate = 22050;
    AudioStreamPlayer engine = null!;
    AudioStreamGeneratorPlayback? playback;
    readonly AudioStreamPlayer[] pool = new AudioStreamPlayer[8];
    int next;
    static AudioStreamWav? ignite, stage, explode;
    readonly Random rng = new(5);
    double brown, low1, low2, phase, level, cutoff = 0.02, crackle;
    double targetLevel, targetCutoff;
    Vector2[] chunk = new Vector2[2048];

    public override void _Ready()
    {
        engine = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = Rate, BufferLength = 0.12f }, VolumeDb = -4 };
        AddChild(engine);
        engine.Play();
        playback = engine.GetStreamPlayback() as AudioStreamGeneratorPlayback;
        for (int i = 0; i < pool.Length; i++) { pool[i] = new AudioStreamPlayer(); AddChild(pool[i]); }
        ignite ??= Synth(0.9, (t, r) => Math.Exp(-t * 5) * (0.8 * Math.Sin(Math.Tau * (55 - 20 * t) * t) + 0.5 * r) , 0.08);
        stage ??= Synth(0.6, (t, r) => (t < 0.012 ? 1 : 0) * r + Math.Exp(-t * 9) * 0.6 * r + Math.Exp(-t * 20) * 0.6 * Math.Sin(Math.Tau * 140 * t), 0.35);
        explode ??= Synth(2.6, (t, r) => Math.Exp(-t * 1.6) * (Math.Min(1, t * 80)) * r * (0.7 + 0.3 * Math.Sin(Math.Tau * 3 * t)) + Math.Exp(-t * 3) * 0.8 * Math.Sin(Math.Tau * 38 * t), 0.06);
    }

    /// <summary>shape(t, noise) → sample; lowpass coefficient smooths the noise.</summary>
    static AudioStreamWav Synth(double seconds, Func<double, double, double> shape, double lowpass)
    {
        var rng = new Random(11);
        int n = (int)(seconds * Rate);
        var data = new byte[n * 2];
        double lp = 0, peak = 1e-9;
        var tmp = new double[n];
        for (int i = 0; i < n; i++)
        {
            lp += (rng.NextDouble() * 2 - 1 - lp) * lowpass;
            tmp[i] = shape(i / (double)Rate, lp * 3);
            peak = Math.Max(peak, Math.Abs(tmp[i]));
        }
        for (int i = 0; i < n; i++)
        {
            short v = (short)Math.Clamp(tmp[i] / peak * 0.9 * 32767, -32768, 32767);
            data[2 * i] = (byte)(v & 0xff); data[2 * i + 1] = (byte)((v >> 8) & 0xff);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = false, Data = data };
    }

    public void Play(Kind kind, double volume)
    {
        var p = pool[next++ % pool.Length];
        p.Stream = kind switch { Kind.Ignite => ignite, Kind.Stage => stage, _ => explode };
        p.VolumeDb = (float)Mathf.LinearToDb(Math.Clamp(volume, 0.02, 1.2));
        p.PitchScale = (float)(0.9 + rng.NextDouble() * 0.2);
        p.Play();
    }

    public void UpdateEngine(Flight f, double delta)
    {
        targetLevel = 0; targetCutoff = 0.01;
        if (f.FocusState is { } s)
        {
            double thrust = 0, max = 0;
            foreach (var e in s.Engines)
            {
                thrust += e.Thrust;
                var d = GameData.Catalog[f.FocusPose!.ById.TryGetValue(e.Id, out var pp) ? pp.Part.Type : "sea"];
                max += Math.Max(d.Sea, d.Vacuum);
            }
            double air = f.Earth.Pressure > 0 ? s.Air.Pressure / f.Earth.Pressure : 0;
            double power = max > 0 ? thrust / max : 0;
            // Inside the vehicle structure some rumble remains in vacuum.
            targetLevel = Math.Clamp(Math.Sqrt(power) * (0.25 + 0.75 * Math.Sqrt(air)) * Math.Min(1.4, 0.6 + thrust / 6e5), 0, 1.3);
            targetCutoff = 0.008 + 0.05 * Math.Sqrt(air) * power + 0.01 * power;
            crackle = power * air;
            if (f.WarpValue > 4) targetLevel = 0;
        }
        Fill();
    }

    void Fill()
    {
        if (playback == null) return;
        int frames = playback.GetFramesAvailable();
        if (frames <= 0) return;
        if (chunk.Length < frames) chunk = new Vector2[frames];
        for (int i = 0; i < frames; i++)
        {
            level += (targetLevel - level) * 0.0004;
            cutoff += (targetCutoff - cutoff) * 0.0004;
            double white = rng.NextDouble() * 2 - 1;
            brown = Math.Clamp(brown + white * 0.04, -1, 1) * 0.998;
            low1 += (white - low1) * cutoff;
            low2 += (low1 - low2) * cutoff;
            phase += Math.Tau * (38 + 14 * level) / Rate;
            double hum = Math.Sin(phase) * 0.35 + Math.Sin(phase * 0.5 + 1) * 0.25;
            double pop = rng.NextDouble() < 0.0008 * crackle ? (rng.NextDouble() * 2 - 1) * 0.8 : 0;
            double sample = level * (low2 * 6 + brown * 0.6 + hum * 0.5 + pop);
            float v = (float)Math.Clamp(sample * 0.6, -1, 1);
            chunk[i] = new Vector2(v, v);
        }
        if (frames == chunk.Length) playback.PushBuffer(chunk);
        else playback.PushBuffer(chunk[..frames]);
    }
}
