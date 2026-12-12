namespace Sim;

public readonly record struct Initial(Vec Position,Vec Velocity,double Angle=0,double Spin=0);
public enum ActionKind { Throttle,Pitch,Sas,Stage,Warp,Focus }
public readonly record struct Command(ActionKind Kind,double Value=0);
public enum EventKind { Ignition,Shutdown,FuelDepleted,MaxQ,Supersonic,Subsonic,EnterAir,ExitAir,Destroyed,Split,Landing,Liftoff,Stage,Focus,Rejected }
public readonly record struct Signal(double Time,EventKind Kind,int CraftId,int PartId=0,double Value=0);

public sealed partial class Simulation
{
    public const double Step=.02;
    public Planet Earth {get;}
    public double Time {get;private set;}
    public int Warp {get;private set;}=1;
    public int Focus {get;private set;}=1;
    readonly int[][] stages;
    readonly List<Craft> fleet=[];
    readonly Queue<Command> pending=[];
    readonly List<Signal> events=[];
    Craft? Active=>fleet.Find(b=>b.Id==Focus);
    public Initial? Motion=>Active is {} b?new(b.R,b.V,b.Angle,b.Spin):null;
    public Simulation(Planet earth,Blueprint blueprint,Initial? start=null)
    {
        if(!(earth.Radius>0 && earth.SurfaceGravity>0 && earth.Sound>0 && earth.ScaleHeight>0 && earth.AtmosphereHeight>=0 && earth.Density>=0 && earth.Pressure>=0 && earth.Terrain>=0))throw new ArgumentException("Invalid planet");
        Earth=earth;
        var errors=blueprint.Validate();
        if(errors.Count>0)throw new ArgumentException(string.Join(", ",errors));
        stages=blueprint.Stages();
        Craft body=new(1,blueprint.Ordered().Select(n=>new Piece(n)).ToList());
        body.Measure();
        if(start is {} s)
        {
            body.R=s.Position;body.V=s.Velocity;body.Angle=body.Hold=s.Angle;body.Spin=s.Spin;
        }
        else
        {
            double foot=body.Parts.Min(p=>body.Arm(p).X-.5*(Math.Abs(Math.Cos(p.N.Angle))*p.D.Height+Math.Abs(Math.Sin(p.N.Angle))*p.D.Width));
            body.R=new(earth.Radius-foot,0);body.V=earth.Surface(body.R);body.Spin=earth.Rotation;body.Grounded=true;
        }
        body.InAir=body.R.Length-earth.Radius<earth.AtmosphereHeight;
        fleet.Add(body);
    }
    public void Submit(Command command)
    {
        var v=command.Value;
        if(!double.IsFinite(v)||!Enum.IsDefined(command.Kind)||command.Kind switch{
            ActionKind.Throttle=>v<0||v>1,ActionKind.Pitch=>Math.Abs(v)>1,ActionKind.Sas=>v!=0&&v!=1,
            ActionKind.Warp=>v%1!=0 || !(v is >=1 and <=4 or >=10 and <=1000),
            ActionKind.Focus=>v%1!=0||v<1||v>int.MaxValue,_=>false})
            throw new ArgumentOutOfRangeException(nameof(command));
        pending.Enqueue(command);
    }
    void Emit(EventKind kind,Craft b,int part=0,double value=0)=>events.Add(new(Time,kind,b.Id,part,value));
    partial void Detach(Craft b,int[] stage);
    partial void Contact(Craft b);
    partial void Observe(Craft b);
    partial void Select(int id);
    void Apply()
    {
        while(pending.TryDequeue(out var cmd))
        {
            if(cmd.Kind==ActionKind.Focus){Select((int)cmd.Value);continue;}
            if(Active is not {} b)continue;
            switch(cmd.Kind)
            {
                case ActionKind.Throttle:b.Throttle=cmd.Value;break;
                case ActionKind.Pitch:b.Pitch=cmd.Value;break;
                case ActionKind.Sas:b.Sas=cmd.Value!=0;b.Hold=b.Angle;break;
                case ActionKind.Warp:Warp=(int)cmd.Value;break;
                case ActionKind.Stage:
                    if(b.Stage>=stages.Length){Emit(EventKind.Rejected,b);break;}
                    var group=stages[b.Stage++];
                    Detach(b,group);
                    foreach(var p in b.Parts)
                        if(group.Contains(p.N.Id) && p.D.Kind==PartKind.Engine)p.Enabled=true;
                    Emit(EventKind.Stage,b);break;
            }
        }
    }

    public IReadOnlyList<Signal> Tick()
    {
        events.Clear();
        Apply();
        if(Warp>4)Warp=1;
        for(int i=0;i<Warp;i++)
        {
            Time+=Step;
            for(int j=fleet.Count-1;j>=0;j--)
            {
                var b=fleet[j];
                bool grounded=b.Grounded;
                b.Integrate(Earth,Time-Step,Step,b.Id!=Focus);
                if(grounded && !b.Grounded)Emit(EventKind.Liftoff,b);
                Observe(b);
                if(!b.Grounded)Contact(b);
            }
        }
        return events.ToArray();
    }
}
