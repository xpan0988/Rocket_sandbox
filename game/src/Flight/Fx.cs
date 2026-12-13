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
        /// <summary>Random 0..1 picking the puff's noise pattern; rotation and spin keep puffs from repeating.</summary>
        public float Seed, Rot, Spin;
        /// <summary>Kind for the shader: 0 exhaust smoke, 1 steam / dust, 2 vapour wisp; for sparks 0 round, 1 streak.</summary>
        public float Kind;
        /// <summary>Incandescence at birth (HDR gain) and its decay time in seconds: hot exhaust cooling into smoke.</summary>
        public float Heat, Cool;
        /// <summary>Streaks: length / width, drawn along Dir (world unit vector).</summary>
        public float Stretch;
        public Vec Dir;
        /// <summary>Growth time constant (s) from Size0 to Size1; 0 = over the whole life.</summary>
        public float Grow;
    }

    sealed class Pool
    {
        public P[] Items;
        public int Count;
        public readonly MultiMeshInstance2D Node;
        readonly MultiMesh mm;
        readonly float[] buffer;
        int evict;
        const int Stride = 16; // Transform2D (8) + colour (4) + custom (4)
        public Pool(int capacity, bool additive)
        {
            Items = new P[capacity];
            buffer = new float[capacity * Stride];
            mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
                UseColors = true,
                UseCustomData = true,
                Mesh = Quad(),
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
            };
            var mat = new ShaderMaterial { Shader = GD.Load<Shader>(additive ? "res://shaders/spark.gdshader" : "res://shaders/smoke.gdshader") };
            mat.SetShaderParameter("noise", ProcTex.Noise);
            Node = new MultiMeshInstance2D { Multimesh = mm, Material = mat };
        }

        /// <summary>Add a particle; when the pool is full the oldest ones are recycled, so the newest
        /// (nearest the nozzle) never go missing.</summary>
        public void Add(in P p)
        {
            if (Count < Items.Length) { Items[Count++] = p; return; }
            Items[evict] = p;
            evict = (evict + 1) % Items.Length;
        }

        public void Step(Flight f, double dt)
        {
            evict = 0;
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
                p.Rot += p.Spin * (float)dt;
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
                float grown = p.Grow > 0 ? 1 - Mathf.Exp(-p.Age / p.Grow) : 1 - (1 - t) * (1 - t) * (1 - t);
                float size = (float)((p.Size0 + (p.Size1 - p.Size0) * grown) * v.Scale);
                if (size < 0.8f) continue;
                var c = v.ToScreen(p.Pos);
                float sx = size, sy = size, rot = p.Rot;
                if (p.Stretch > 1)
                {
                    var d = v.Offset(p.Dir) - v.Center;
                    rot = Mathf.Atan2(d.Y, d.X);
                    sx = size * p.Stretch;
                }
                float reach = Math.Max(sx, sy);
                if (c.X < -reach - margin || c.Y < -reach - margin || c.X > screen.X + reach + margin || c.Y > screen.Y + reach + margin) continue;
                var col = p.C0.Lerp(p.C1, t);
                float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
                int o = n * Stride;
                buffer[o + 0] = cs * sx; buffer[o + 1] = -sn * sy; buffer[o + 2] = 0; buffer[o + 3] = c.X;
                buffer[o + 4] = sn * sx; buffer[o + 5] = cs * sy; buffer[o + 6] = 0; buffer[o + 7] = c.Y;
                buffer[o + 8] = col.R; buffer[o + 9] = col.G; buffer[o + 10] = col.B; buffer[o + 11] = col.A;
                float heat = p.Heat > 0 ? p.Heat * Mathf.Exp(-p.Age / Math.Max(p.Cool, 1e-3f)) : 0;
                buffer[o + 12] = t; buffer[o + 13] = p.Seed; buffer[o + 14] = p.Kind; buffer[o + 15] = heat;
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
    readonly Pool smoke = new(6000, false);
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

    float Seed() => (float)R();
    float Angle() => (float)(R() * Math.Tau);
    float Spin(double max) => (float)(S() * max);

    void Emit(double dt)
    {
        foreach (var pose in f.Poses.Values)
        {
            var s = pose.S;
            double dens = f.Earth.Density > 0 ? s.Air.Density / f.Earth.Density : 0;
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
                bool solid = d.Kind == PartKind.Solid;
                double exit = d.Geometry.Exit > 0 ? d.Geometry.Exit / 2 : d.Width * 0.4;
                // In vacuum the plume shader carries the whole flame: no smoke, no glowing puffs.
                if (dens <= 0.002) continue;

                // Exhaust trail. Puffs are laid by distance as well as by time, so the column stays continuous at
                // any speed; each starts where the visible flame ends, still glowing, and cools into smoke.
                // Solid motors leave a dense white aluminium-oxide column, kerosene a thin brownish haze.
                double flame = PlumeLayer.FlameLength(d, Math.Sqrt(Math.Clamp(power, 0, 1.2)), 1 - Math.Clamp(s.Air.Pressure / Math.Max(f.Earth.Pressure, 1e-9), 0, 1));
                double size0 = Math.Max(exit * 4, d.Width * (solid ? 2.2 : 1.6));
                double travelled = (nozzle - prevNozzle).Length;
                double want = Math.Max(travelled / (size0 * 0.35), dt * (solid ? 80 : 45) * Math.Pow(power, 0.7));
                int puffs = Count(Math.Min(want, dt * 500) * Math.Min(1, dens * 3 + 0.25));
                double thick = Math.Min(1, dens * 1.6);
                for (int i = 0; i < puffs; i++)
                {
                    double along = R();
                    float shade = (float)(solid ? 0.84 + 0.1 * R() : 0.62 + 0.12 * R());
                    double down = flame * (0.7 + 0.35 * R());
                    smoke.Add(new P
                    {
                        Pos = Gfx.Lerp(prevNozzle, nozzle, along) + exhaust * down + Jitter(size0 * 0.25),
                        // Exhaust leaves at km/s and is stopped by the air within the flame: the smoke is born
                        // nearly at rest in the air, still moving a little away from the nozzle.
                        Vel = air + (exhaust * (8 + 22 * R()) + Jitter(4)) * thick + (pose.Vel - air) * 0.08,
                        Life = (float)(solid ? 7 + 6 * R() : 4 + 4 * R()),
                        Size0 = (float)size0, Size1 = (float)(size0 * (solid ? 5 + 3 * R() : 4 + 2.5 * R())), Grow = (float)(1.2 + 1.5 * R()),
                        C0 = new Color(shade, shade * 0.97f, shade * (solid ? 0.95f : 0.88f), (float)((solid ? 0.62 : 0.3) * thick)),
                        C1 = new Color(shade * 0.92f, shade * 0.92f, shade * 0.93f, 0),
                        Drag = 0.9f, Sink = 0.3f,
                        Seed = Seed(), Rot = Angle(), Spin = Spin(0.6),
                        Heat = (float)((solid ? 2.6 : 1.4) * power), Cool = (float)(solid ? 0.22 : 0.12),
                    });
                }

                // Ground interaction: the jet hits the pad or the ground and billows sideways as steam and dust.
                double lon = Math.Atan2(nozzle.Y, nozzle.X) - f.Earth.Rotation * f.RenderTime;
                double groundR = f.Earth.Radius + f.Sim.TerrainHeight(lon);
                var up = nozzle * (1 / nozzle.Length);
                double height = nozzle.Length - groundR;
                double reach = 25 + 40 * power;
                if (height < reach && exhaust.Dot(up) < -0.3)
                {
                    double k = 1 - Math.Max(0, height) / reach;
                    int billow = Count(dt * 150 * k * power);
                    var groundPoint = nozzle - up * height;
                    var side = up.Tangent;
                    bool steam = s.Landed || height < 8;
                    for (int i = 0; i < billow; i++)
                    {
                        double dir = R() < 0.5 ? -1 : 1;
                        double speed = 25 + 70 * R();
                        float shade = (float)(steam ? 0.95 + 0.04 * R() : 0.8 + 0.1 * R());
                        smoke.Add(new P
                        {
                            Pos = groundPoint + up * (0.5 + 2 * R()) + side * (dir * R() * d.Width),
                            Vel = air + side * (dir * speed) + up * (3 + 16 * R() * R()),
                            Life = (float)(6 + 8 * R()),
                            Size0 = (float)(1.5 + 2 * R()), Size1 = (float)(12 + 18 * R()), Grow = (float)(2 + 2 * R()),
                            C0 = steam ? new Color(shade, shade, shade + 0.01f, 0.8f) : new Color(shade, shade * 0.95f, shade * 0.88f, 0.7f),
                            C1 = new Color(0.86f, 0.86f, 0.88f, 0),
                            Drag = 0.5f + (float)(0.4 * R()), Sink = -0.22f,
                            Seed = Seed(), Rot = Angle(), Spin = Spin(0.4), Kind = 1,
                            Heat = (float)(0.6 * power * k), Cool = 0.15f,
                        });
                    }
                }
            }

            // Transonic vapour: wisps shed from the trailing edge of the collar (the collar itself is VapourLayer).
            double vapour = VapourLayer.Strength(f, s);
            if (vapour > 0 && pose.Id == f.Curr.Focus)
            {
                var flow = pose.Vel - f.Earth.Surface(pose.Pos);
                if (flow.Length > 1)
                {
                    var back = flow * (-1 / flow.Length);
                    double radius = VapourLayer.Radius(pose);
                    for (int i = 0; i < Count(dt * 90 * vapour); i++)
                    {
                        var at = pose.Pos + back * (pose.Length * (0.1 + 0.4 * R())) + back.Tangent * (S() * radius * 1.6);
                        smoke.Add(new P
                        {
                            Pos = at,
                            Vel = f.Earth.Surface(pose.Pos) + flow * (0.82 + 0.1 * R()),
                            Life = (float)(0.25 + 0.25 * R()), Size0 = (float)(radius * 0.5), Size1 = (float)(radius * 1.4),
                            C0 = new Color(1, 1, 1, (float)(0.32 * vapour)), C1 = new Color(1, 1, 1, 0), Drag = 3,
                            Seed = Seed(), Rot = Angle(), Kind = 2,
                        });
                    }
                }
            }

            // Re-entry: incandescent streaks peel off the sheath and stream back along the flow.
            double plasma = GlowLayer.PlasmaIntensity(s);
            if (plasma > 0.02)
            {
                var flow = pose.Vel - f.Earth.Surface(pose.Pos);
                var back = flow.Length > 1 ? flow * (-1 / flow.Length) : Gfx.Dir(pose.Angle) * -1;
                for (int i = 0; i < Count(dt * 140 * plasma); i++)
                {
                    double size = pose.Length * (0.05 + 0.08 * R());
                    glow.Add(new P
                    {
                        Pos = pose.Pos + back.Tangent * (S() * pose.Length * 0.45) + back * (pose.Length * (0.1 + 0.3 * R())),
                        Vel = pose.Vel - flow * (0.15 + 0.25 * R()),
                        Life = (float)(0.2 + 0.35 * R()), Size0 = (float)size, Size1 = (float)(size * 2.2),
                        C0 = new Color(1f, 0.72f, 0.42f, (float)(0.9 * plasma)), C1 = new Color(1f, 0.28f, 0.08f, 0), Drag = 0.4f,
                        Seed = Seed(), Kind = 1, Stretch = (float)(4 + 5 * R()), Dir = back, Heat = 2.2f, Cool = 10,
                    });
                }
            }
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
        for (int i = 0; i < 24; i++)
            glow.Add(new P { Pos = nozzle + Jitter(d.Width * 0.4), Vel = pose.Vel + Jitter(20) - engine.Axis * 30, Life = (float)(0.3 + 0.3 * R()), Size0 = (float)d.Width, Size1 = (float)(d.Width * 3), C0 = new Color(1, 0.8f, 0.5f, 0.8f), C1 = new Color(1, 0.3f, 0.1f, 0), Drag = 1, Seed = Seed(), Heat = 2.5f, Cool = 10 });
        if (!pose.S.Landed || pose.S.Air.Density <= 0) return;
        for (int i = 0; i < 110; i++)
        {
            double dir = R() < 0.5 ? -1 : 1;
            smoke.Add(new P
            {
                Pos = nozzle - up * (d.Height * 0.5) + side * (dir * R() * 6),
                Vel = air + side * (dir * (20 + 60 * R())) + up * (3 + 18 * R() * R()),
                Life = (float)(7 + 8 * R()), Size0 = (float)(2 + 3 * R()), Size1 = (float)(14 + 18 * R()),
                C0 = new Color(0.98f, 0.98f, 1f, 0.8f), C1 = new Color(0.9f, 0.9f, 0.92f, 0), Drag = 0.5f + (float)(0.4 * R()), Sink = -0.2f,
                Seed = Seed(), Rot = Angle(), Spin = Spin(0.4), Kind = 1,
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
        for (int i = 0; i < 46; i++)
            glow.Add(new P
            {
                Pos = part.Position + Jitter(size * 0.5),
                Vel = vel + Jitter(12 + 30 * R()) * (fuel ? 1.4 : 1),
                Life = (float)(0.5 + 0.9 * R()), Size0 = (float)(scale * 0.8), Size1 = (float)(scale * (2.5 + 2 * R())),
                C0 = new Color(1f, 0.85f, 0.45f, 0.95f), C1 = new Color(0.9f, 0.2f, 0.05f, 0), Drag = 1.6f,
                Seed = Seed(), Heat = fuel ? 3f : 2f, Cool = 10,
            });
        for (int i = 0; i < 24; i++)
        {
            var fly = Jitter(40 + 60 * R());
            glow.Add(new P
            {
                Pos = part.Position + Jitter(size * 0.3), Vel = vel + fly,
                Life = (float)(0.6 + 0.8 * R()), Size0 = (float)(size * 0.06), Size1 = (float)(size * 0.04),
                C0 = new Color(1f, 0.85f, 0.55f, 1), C1 = new Color(1f, 0.35f, 0.1f, 0), Drag = 0.3f, Sink = 4f,
                Seed = Seed(), Kind = 1, Stretch = 6, Dir = fly * (1 / Math.Max(fly.Length, 1e-6)), Heat = 3f, Cool = 10,
            });
        }
        for (int i = 0; i < 40; i++)
            smoke.Add(new P
            {
                Pos = part.Position + Jitter(size),
                Vel = air + (vel - air) * 0.3 + Jitter(10),
                Life = (float)(4 + 5 * R()), Size0 = (float)(scale * 0.8), Size1 = (float)(scale * (4 + 3 * R())),
                C0 = new Color(0.2f, 0.18f, 0.17f, 0.8f), C1 = new Color(0.35f, 0.34f, 0.34f, 0), Drag = 0.8f, Sink = -0.3f,
                Seed = Seed(), Rot = Angle(), Spin = Spin(0.5), Heat = fuel ? 2.2f : 1.2f, Cool = 0.5f,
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
