using System;
using System.Collections.Generic;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// Particle effects in world (geocentric, double) coordinates, rendered through MultiMesh in camera-relative
/// pixels. Smoke relaxes towards the co-rotating air, spreads slowly and sinks; flame and explosions glow.
/// Everything is spawned from snapshot data and Frame.Events; nothing feeds back into the simulation.
/// </summary>
public sealed partial class Fx
{
    struct P
    {
        public Vec Pos, Vel;
        public float Age, Life, Size0, Size1, Drag, Sink;
        public Color C0, C1;
    }

    sealed class Pool
    {
        public P[] Items;
        public int Count;
        public readonly MultiMeshInstance2D Node;
        readonly MultiMesh mm;
        float[] buffer;
        public Pool(int capacity, bool additive)
        {
            Items = new P[capacity];
            buffer = new float[capacity * 12];
            mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
                UseColors = true,
                Mesh = Quad(),
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
            };
            Node = new MultiMeshInstance2D { Multimesh = mm, Texture = Gfx.Soft };
            if (additive) Node.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
            else Node.Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/smoke.gdshader") };
        }

        public bool Full => Count >= Items.Length;
        public void Add(in P p) { if (Count < Items.Length) Items[Count++] = p; }

        public void Step(Flight f, double dt)
        {
            int w = 0;
            for (int i = 0; i < Count; i++)
            {
                ref var p = ref Items[i];
                p.Age += (float)dt;
                if (p.Age >= p.Life) continue;
                var air = f.Earth.Surface(p.Pos);
                var up = p.Pos * (1 / p.Pos.Length);
                p.Vel += ((air - p.Vel) * p.Drag - up * p.Sink) * dt;
                p.Pos += p.Vel * dt;
                // Do not tunnel into the ground.
                double ground = f.Earth.Radius + f.Sim.TerrainHeight(Math.Atan2(p.Pos.Y, p.Pos.X) - f.Earth.Rotation * f.RenderTime);
                double r = p.Pos.Length;
                if (r < ground + p.Size0 * 0.3)
                {
                    p.Pos = up * (ground + p.Size0 * 0.3);
                    double vr = (p.Vel - air).Dot(up);
                    if (vr < 0) p.Vel -= up * vr;
                }
                Items[w++] = p;
            }
            Count = w;
        }

        public void Render(View v, Vector2 screen)
        {
            int n = 0;
            float margin = 200;
            for (int i = 0; i < Count; i++)
            {
                ref var p = ref Items[i];
                float t = p.Age / p.Life;
                float size = (float)((p.Size0 + (p.Size1 - p.Size0) * (1 - (1 - t) * (1 - t))) * v.Scale);
                if (size < 0.8f) continue;
                var c = v.ToScreen(p.Pos);
                if (c.X < -size - margin || c.Y < -size - margin || c.X > screen.X + size + margin || c.Y > screen.Y + size + margin) continue;
                var col = p.C0.Lerp(p.C1, t);
                int o = n * 12;
                buffer[o + 0] = size; buffer[o + 1] = 0; buffer[o + 2] = 0; buffer[o + 3] = c.X;
                buffer[o + 4] = 0; buffer[o + 5] = size; buffer[o + 6] = 0; buffer[o + 7] = c.Y;
                buffer[o + 8] = col.R; buffer[o + 9] = col.G; buffer[o + 10] = col.B; buffer[o + 11] = col.A;
                n++;
            }
            if (n > 0) mm.Buffer = buffer;
            mm.VisibleInstanceCount = n;
        }

        static ArrayMesh Quad()
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = new Vector2[] { new(-0.5f, -0.5f), new(0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, 0.5f) };
            arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(0, 0), new(1, 0), new(1, 1), new(0, 0), new(1, 1), new(0, 1) };
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }

    struct Shard { public Vec Pos, Vel; public double Angle, Spin, Size; public float Age, Life; public Color Col; }

    readonly Flight f;
    readonly Pool smoke = new(5000, false);
    readonly Pool glow = new(2500, true);
    readonly List<Shard> shards = new();
    readonly ShardLayer shardLayer;
    readonly Random rng = new(1);
    readonly Dictionary<int, Vec> lastNozzle = new();
    public int Live => smoke.Count + glow.Count + shards.Count;
    public double Flash;

    public Fx(Flight f) { this.f = f; shardLayer = new ShardLayer(this); }

    public void AddBackTo(Node parent) { smoke.Node.Name = "Smoke"; parent.AddChild(smoke.Node); }
    public void AddFrontTo(Node parent) { glow.Node.Name = "Sparks"; shardLayer.Name = "Shards"; parent.AddChild(glow.Node); parent.AddChild(shardLayer); }

    double R() => rng.NextDouble();
    double S() => rng.NextDouble() * 2 - 1;
    Vec Jitter(double r) => new(S() * r, S() * r);

    public void Step(double simDt, double realDt)
    {
        var v = f.View;
        if (simDt > 0) Emit(simDt);
        smoke.Step(f, simDt);
        glow.Step(f, simDt);
        for (int i = shards.Count - 1; i >= 0; i--)
        {
            var s = shards[i];
            s.Age += (float)simDt;
            if (s.Age > s.Life) { shards.RemoveAt(i); continue; }
            s.Vel += (f.Earth.Gravity(s.Pos) + (f.Earth.Surface(s.Pos) - s.Vel) * 0.25) * simDt;
            s.Pos += s.Vel * simDt;
            s.Angle += s.Spin * simDt;
            shards[i] = s;
        }
        Flash = Math.Max(0, Flash - realDt * 3);
        smoke.Render(v, f.Screen);
        glow.Render(v, f.Screen);
        // Plume light on the smoke (sources gathered by the plume layer last frame).
        if (smoke.Node.Material is ShaderMaterial sm)
        {
            var src = f.Crafts.Plumes.Sources;
            var arr = new Vector4[8];
            for (int i = 0; i < src.Count && i < 8; i++) arr[i] = src[i];
            sm.SetShaderParameter("plumes", arr);
            sm.SetShaderParameter("plume_count", Math.Min(src.Count, 8));
        }
        shardLayer.QueueRedraw();
    }

    void Emit(double dt)
    {
        foreach (var pose in f.Poses.Values)
        {
            var s = pose.S;
            double dens = f.Earth.Density > 0 ? s.Air.Density / f.Earth.Density : 0;
            double ratio = f.Earth.Pressure > 0 ? s.Air.Pressure / f.Earth.Pressure : 0;
            foreach (var e in s.Engines)
            {
                if (!pose.ById.TryGetValue(e.Id, out var part)) continue;
                var d = part.Def;
                var axis = part.Axis;
                var nozzle = part.Pos - axis * (d.Height / 2);
                Vec prevNozzle = lastNozzle.TryGetValue(e.Id, out var ln) ? ln : nozzle;
                lastNozzle[e.Id] = nozzle;
                if (e.Thrust <= 0) continue;
                double power = Math.Clamp(e.Thrust / Math.Max(d.Sea, d.Vacuum), 0, 1.2);
                var exhaust = axis.Rotate(e.Gimbal) * -1;
                var air = f.Earth.Surface(nozzle);

                // Flame turbulence (additive) in and out of the atmosphere.
                int flames = Count(dt * 70 * power * (1 - ratio)); // the plume shader carries the flame in dense air
                for (int i = 0; i < flames && !glow.Full; i++)
                {
                    double along = R();
                    glow.Add(new P
                    {
                        Pos = Gfx.Lerp(prevNozzle, nozzle, along) + Jitter(d.Width * 0.15),
                        Vel = pose.Vel + exhaust * (60 + 40 * R()) + Jitter(8 + 25 * (1 - ratio)),
                        Life = (float)(0.12 + 0.2 * R()),
                        Size0 = (float)(d.Width * 0.7), Size1 = (float)(d.Width * (1.4 + 2 * (1 - ratio))),
                        C0 = new Color(1f, 0.75f, 0.4f, 0.55f), C1 = new Color(1f, 0.3f, 0.1f, 0),
                        Drag = 0.2f,
                    });
                }
                if (dens <= 0.002) continue;
                // Exhaust smoke trail: spawned along the path travelled this frame so it stays continuous at speed.
                bool solid = d.Kind == PartKind.Solid;
                int puffs = Count(dt * (solid ? 60 : 34) * Math.Pow(power, 0.7) * Math.Sqrt(dens));
                for (int i = 0; i < puffs && !smoke.Full; i++)
                {
                    double along = R();
                    float shade = (float)(0.78 + 0.12 * R());
                    smoke.Add(new P
                    {
                        Pos = Gfx.Lerp(prevNozzle, nozzle, along) + exhaust * (d.Width * (1 + 2 * R())) + Jitter(d.Width * 0.4),
                        Vel = pose.Vel + exhaust * (20 + 30 * R()) + Jitter(5),
                        Life = (float)(6 + 6 * R()),
                        Size0 = (float)(d.Width * (solid ? 1.8 : 1.2)), Size1 = (float)(d.Width * (solid ? 8 + 5 * R() : 5 + 4 * R())),
                        C0 = new Color(shade, shade * 0.97f, shade * 0.93f, (float)((solid ? 0.85 : 0.5) * Math.Min(1, dens * 1.5))),
                        C1 = new Color(shade * 0.9f, shade * 0.9f, shade * 0.92f, 0),
                        Drag = 0.9f, Sink = 0.35f,
                    });
                }
                // Ground interaction: the jet hits the pad/ground and billows sideways.
                double lon = Math.Atan2(nozzle.Y, nozzle.X) - f.Earth.Rotation * f.RenderTime;
                double groundR = f.Earth.Radius + f.Sim.TerrainHeight(lon);
                var up = nozzle * (1 / nozzle.Length);
                double height = nozzle.Length - groundR;
                double reach = 25 + 40 * power;
                if (height < reach && exhaust.Dot(up) < -0.3)
                {
                    double k = 1 - Math.Max(0, height) / reach;
                    int billow = Count(dt * 90 * k * power);
                    var hit = up * groundR + (nozzle - up * nozzle.Dot(up)) * 0;
                    var groundPoint = nozzle - up * height;
                    var side = up.Tangent;
                    for (int i = 0; i < billow && !smoke.Full; i++)
                    {
                        double dir = R() < 0.5 ? -1 : 1;
                        float shade = (float)(0.86 + 0.1 * R());
                        bool steam = s.Landed || height < 8;
                        smoke.Add(new P
                        {
                            Pos = groundPoint + up * (1 + 2 * R()) + side * (dir * R() * d.Width),
                            Vel = air + side * (dir * (35 + 60 * R())) + up * (4 + 14 * R()),
                            Life = (float)(5 + 7 * R()),
                            Size0 = (float)(2 + 2 * R()), Size1 = (float)(14 + 14 * R()),
                            C0 = steam ? new Color(0.97f, 0.97f, 0.98f, 0.7f) : new Color(shade, shade * 0.96f, shade * 0.9f, 0.6f),
                            C1 = new Color(0.85f, 0.85f, 0.87f, 0),
                            Drag = 0.55f, Sink = -0.25f,
                        });
                    }
                    _ = hit;
                }
            }

            // Transonic vapour and re-entry plasma trail
            double vapour = (1 - Math.Abs(s.Mach - 1.0) / 0.13) * Gfx.Smooth(0.08, 0.5, dens);
            if (vapour > 0 && pose.Id == f.Curr.Focus)
                for (int i = 0; i < Count(dt * 60 * vapour) && !smoke.Full; i++)
                    smoke.Add(new P
                    {
                        Pos = pose.Pos + Gfx.Dir(pose.Angle) * (pose.Length * (0.1 - 0.5 * R())) + Jitter(2),
                        Vel = f.Earth.Surface(pose.Pos) + (pose.Vel - f.Earth.Surface(pose.Pos)) * 0.92,
                        Life = 0.35f, Size0 = 3, Size1 = 7,
                        C0 = new Color(1, 1, 1, (float)(0.35 * vapour)), C1 = new Color(1, 1, 1, 0), Drag = 3,
                    });
            double plasma = GlowLayer.PlasmaIntensity(s);
            if (plasma > 0.02)
                for (int i = 0; i < Count(dt * 80 * plasma) && !glow.Full; i++)
                    glow.Add(new P
                    {
                        Pos = pose.Pos + Jitter(pose.Length * 0.4),
                        Vel = pose.Vel + (f.Earth.Surface(pose.Pos) - pose.Vel) * (0.05 + 0.1 * R()),
                        Life = (float)(0.25 + 0.3 * R()), Size0 = (float)(pose.Length * 0.4), Size1 = (float)(pose.Length * 0.9),
                        C0 = new Color(1f, 0.55f, 0.45f, (float)(0.5 * plasma)), C1 = new Color(0.8f, 0.3f, 0.9f, 0), Drag = 0.5f,
                    });
        }
    }

    int Count(double expected)
    {
        int n = (int)expected;
        if (R() < expected - n) n++;
        return n;
    }

    /// <summary>Steam deluge and dust burst when an engine lights on the ground.</summary>
    public void Ignition(Pose pose, PartPose engine)
    {
        var d = engine.Def;
        var nozzle = engine.Pos - engine.Axis * (d.Height / 2);
        var up = nozzle * (1 / nozzle.Length);
        var side = up.Tangent;
        var air = f.Earth.Surface(nozzle);
        Flash = Math.Max(Flash, 0.25);
        for (int i = 0; i < 24 && !glow.Full; i++)
            glow.Add(new P { Pos = nozzle + Jitter(d.Width * 0.4), Vel = pose.Vel + Jitter(20) - engine.Axis * 30, Life = (float)(0.3 + 0.3 * R()), Size0 = (float)d.Width, Size1 = (float)(d.Width * 3), C0 = new Color(1, 0.8f, 0.5f, 0.8f), C1 = new Color(1, 0.3f, 0.1f, 0), Drag = 1 });
        if (!pose.S.Landed || pose.S.Air.Density <= 0) return;
        for (int i = 0; i < 70 && !smoke.Full; i++)
        {
            double dir = R() < 0.5 ? -1 : 1;
            smoke.Add(new P
            {
                Pos = nozzle - up * (d.Height * 0.5) + side * (dir * R() * 6),
                Vel = air + side * (dir * (25 + 55 * R())) + up * (3 + 18 * R()),
                Life = (float)(7 + 8 * R()), Size0 = (float)(3 + 3 * R()), Size1 = (float)(16 + 16 * R()),
                C0 = new Color(0.98f, 0.98f, 1f, 0.75f), C1 = new Color(0.9f, 0.9f, 0.92f, 0), Drag = 0.5f, Sink = -0.2f,
            });
        }
    }

    public void Explode(PartState part, Vec vel)
    {
        var def = GameData.Catalog[part.Type];
        double size = Math.Max(def.Width, def.Height);
        bool fuel = part.HasFuel;
        double scale = size * (fuel ? 1.8 : 1);
        Flash = Math.Max(Flash, 0.6);
        var air = f.Earth.Surface(part.Position);
        for (int i = 0; i < 46 && !glow.Full; i++)
            glow.Add(new P
            {
                Pos = part.Position + Jitter(size * 0.5),
                Vel = vel + Jitter(12 + 30 * R()) * (fuel ? 1.4 : 1),
                Life = (float)(0.5 + 0.9 * R()), Size0 = (float)(scale * 0.8), Size1 = (float)(scale * (2.5 + 2 * R())),
                C0 = new Color(1f, 0.85f, 0.45f, 0.95f), C1 = new Color(0.9f, 0.2f, 0.05f, 0), Drag = 1.6f,
            });
        for (int i = 0; i < 34 && !smoke.Full; i++)
            smoke.Add(new P
            {
                Pos = part.Position + Jitter(size),
                Vel = air + (vel - air) * 0.3 + Jitter(10),
                Life = (float)(4 + 5 * R()), Size0 = (float)(scale * 0.8), Size1 = (float)(scale * (4 + 3 * R())),
                C0 = new Color(0.2f, 0.18f, 0.17f, 0.75f), C1 = new Color(0.35f, 0.34f, 0.34f, 0), Drag = 0.8f, Sink = -0.3f,
            });
        var col = PartArt.KindColor(def.Kind);
        for (int i = 0; i < 14; i++)
            shards.Add(new Shard
            {
                Pos = part.Position + Jitter(size * 0.4), Vel = vel + Jitter(18 + 25 * R()),
                Angle = R() * Math.Tau, Spin = S() * 12, Size = size * (0.12 + 0.2 * R()),
                Life = (float)(3 + 3 * R()), Col = i % 3 == 0 ? new Color(0.25f, 0.25f, 0.27f) : col,
            });
        if (shards.Count > 400) shards.RemoveRange(0, shards.Count - 400);
    }

    sealed partial class ShardLayer : Node2D
    {
        readonly Fx fx;
        public ShardLayer(Fx fx) { this.fx = fx; }
        public override void _Draw()
        {
            var v = fx.f.View;
            foreach (var s in fx.shards)
            {
                double px = s.Size * v.Scale;
                if (px < 0.7) continue;
                float a = Math.Clamp((s.Life - s.Age) / 1.2f, 0, 1);
                double c = Math.Cos(s.Angle), sn = Math.Sin(s.Angle);
                Vector2 P(double x, double y) => v.ToScreen(s.Pos + new Vec(x * c - y * sn, x * sn + y * c));
                Gfx.Fan(this, new[] { P(-s.Size, -s.Size * 0.4), P(s.Size * 0.8, -s.Size * 0.6), P(s.Size, s.Size * 0.5), P(-s.Size * 0.6, s.Size * 0.4) }, new Color(s.Col, a));
                var ember = new Color(1, 0.55f, 0.2f, a * Math.Clamp(1 - s.Age / 1.5f, 0, 1));
                if (ember.A > 0.02f) Gfx.Fan(this, Gfx.Circle(P(0, 0), (float)Math.Max(1.5, px * 0.5), 8), ember);
            }
            if (fx.Flash > 0.01)
                DrawRect(new Rect2(Vector2.Zero, fx.f.Screen), new Color(1, 0.9f, 0.75f, (float)(fx.Flash * 0.25 * (1 - fx.f.Cam.MapFactor))));
        }
    }
}
