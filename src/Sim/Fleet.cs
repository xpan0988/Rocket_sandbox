namespace Sim;

public enum Precision { Foreground, Ballistic, Rails }
public sealed partial class Simulation
{
    partial void Detach(Craft b,int[] stage)
    {
        var joints=b.Parts.Where(p=>p.D.Kind==PartKind.Separator && stage.Contains(p.N.Id) && b.Parts.Any(q=>q.N.Id==p.N.Parent)).ToArray();
        if(joints.Length==0)return;
        var groups=Rebuild(b,joints.Select(p=>p.N.Id).ToHashSet());
        foreach(var joint in joints)
        {
            var lower=groups.Single(g=>g.Parts.Contains(joint));
            var upper=groups.Single(g=>g.Parts.Any(p=>p.N.Id==joint.N.Parent));
            var plug=joint.D.Ports[joint.N.Mount.Plug];
            var kick=new Vec(-joint.D.Impulse,0).Rotate(b.Angle+joint.N.Angle+plug.Angle);
            lower.V+=kick/lower.Mass;
            upper.V-=kick/upper.Mass;
            foreach(var p in lower.Parts)p.Thrust=p.Gimbal=0;
        }
    }
    partial void Select(int id)
    {
        var next=fleet.Find(b=>b.Id==id);
        if(next==null){events.Add(new(Time,EventKind.Rejected,id));return;}
        if(next.Id==Focus)return;
        if(Active is {} old)
        {
            old.Throttle=old.Pitch=0;old.Sas=false;
        }
        Focus=id;Warp=1;
        Emit(EventKind.Focus,next);
    }
    bool SafeOrbit(Craft b)=>!b.Grounded && !b.Powered &&
        Orbit.Measure(Earth,b.R,b.V) is {Period:not null} o &&
        o.Periapsis>Math.Max(Earth.AtmosphereHeight,Earth.Terrain+b.Extent);
    public bool CanWarp=>Active is {} b && SafeOrbit(b);
    bool Rails(Craft b)=> (b.Id!=Focus || Warp>4) && SafeOrbit(b);
    public Initial? Locate(int id)=>fleet.Find(b=>b.Id==id) is {} b?new(b.R,b.V,b.Angle,b.Spin):null;
    public Precision Mode(int id)
    {
        var b=fleet.Single(b=>b.Id==id);
        return Rails(b)?Precision.Rails:b.Id==Focus?Precision.Foreground:Precision.Ballistic;
    }

    void AdvanceFleet()
    {
        if(Warp>4 && (!CanWarp || Active!.Pitch!=0))
        {
            Warp=1;
            events.Add(new(Time,EventKind.Rejected,Focus));
        }
        // A ballistic fragment must still see every contact tick during player warp.
        int stride=Warp>4 && fleet.All(Rails)?Warp:1;
        for(int i=0;i<Warp;i+=stride)
        {
            double dt=Step*stride;
            Time+=dt;
            for(int j=fleet.Count-1;j>=0;j--)
            {
                var b=fleet[j];
                bool grounded=b.Grounded;
                if(Rails(b))
                {
                    var orbit=Orbit.Measure(Earth,b.R,b.V);
                    (b.R,b.V)=orbit.Coast(b.R,b.V,dt);
                    b.A=Earth.Gravity(b.R);
                    b.Angle=Math.IEEERemainder(b.Angle+b.Spin*dt,Math.Tau);
                    foreach(var p in b.Parts)p.Thrust=p.Gimbal=0;
                }
                else b.Integrate(Earth,Time-dt,dt,b.Id!=Focus);
                if(grounded && !b.Grounded)Emit(EventKind.Liftoff,b);
                Observe(b);
                if(!b.Grounded)Contact(b);
            }
        }
    }
}
