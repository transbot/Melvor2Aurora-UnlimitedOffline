using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.OfflineProgress;
using Godot;

namespace Aurora.Features;

/// <summary>One provider per scene tree, independent of registry enumeration order.</summary>
internal sealed class Runtime
{
    private readonly SceneTree tree;
    private readonly ProgressDisplay display;
    internal bool Configurable => ready && !stopped;
    private readonly string owner;
    private readonly Func<Game,(bool Active,bool Busy,double CoveredMs)> claim;
    private readonly ConditionalWeakTable<Game, object> observed = new();
    private readonly string settings;
    private Main? main;
    private Session? session;
    private bool stopped;
    private bool ready;
    internal static Runtime? Current { get; private set; }
    internal string DirectoryPath { get; }
    internal Limit Mode { get; private set; } = Limit.Game;
    internal string Status { get; private set; } = "ready";
    internal bool Busy => session?.Running == true;
    internal Session? Progress => session;

    private Runtime(SceneTree scene)
    {
        tree = scene;
        display = new ProgressDisplay(tree);
        owner = "Aurora.Offline.v1." + tree.GetInstanceId();
        claim = Inspect;
        DirectoryPath = Path.Combine(OS.GetUserDataDir(),"mods","aurora_offline");
        settings = Path.Combine(DirectoryPath,"settings.json");
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            Mode = Storage.ReadLimit(settings);
            ready = true;
        }
        catch (Exception e) { Problem("settings.error",e); }
    }

    internal static void Start()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || Current != null) return;
        var instance = new Runtime(tree);
        if (AppDomain.CurrentDomain.GetData(instance.owner)!=null) return;
        Current = instance;
        AppDomain.CurrentDomain.SetData(instance.owner, instance.claim);
        tree.NodeAdded += instance.Added;
        tree.ProcessFrame += instance.Poll;
        tree.PhysicsFrame += instance.Advance;
        tree.Root.TreeExiting += instance.Stop;
        foreach (var child in tree.Root.GetChildren()) instance.Added(child);
    }

    internal void Configure(Limit value)
    {
        if (Busy || !ready || stopped) return;
        try
        {
            Storage.SetLimit(settings,value);
            Mode = value;
            Status = "saved";
        }
        catch (Exception e) { Problem("settings.error",e); }
    }

    private (bool, bool, double) Inspect(Game game)
    {
        if (stopped) return (false,false,0);
        var job = session;
        if (job!=null && ReferenceEquals(job.Game,game))
            return (Mode!=Limit.Game,job.Running,job.CoveredMs);
        return (ready && Mode!=Limit.Game,false,0);
    }

    private void Added(Node node)
    {
        if (node is not Main value || ReferenceEquals(main,value)) return;
        Unhook();
        main = value;
        main.StateChanged += Changed;
        main.TreeExiting += Unhook;
        Changed(main,EventArgs.Empty);
    }

    private void Changed(object? sender,EventArgs args)
    {
        if (stopped || !ReferenceEquals(sender,main)) return;
        var state = main?.State as IGameState;
        var game = state?.Game;
        if (session!=null && ReferenceEquals(session.Game,game)) return;
        End();
        if (game==null || state==null || !game.IsSaveLoaded || !ready || observed.TryGetValue(game,out _)) return;
        observed.Add(game,new object());
        Status = "ready";
        if (Mode==Limit.Game || game.LoadedSaveTimestamp<=DateTime.UnixEpoch) return;
        try
        {
            // Read only the duration selected by this load; never use time spent
            // in the menu, on the worker, or in a later manual request.
            const BindingFlags api=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
            object? read(string name)=>state.GetType().GetProperty(name,api)?.GetValue(state);
            if (read("LoadOfflineDiff") is not double elapsed ||
                read("OfflineCounter") is not ProgressCounter counter)
                throw new MissingMemberException("Load timing unavailable");
            if (!Plan.Valid(elapsed) || game.LoadedSaveTimestamp>DateTime.Now ||
                elapsed>(DateTime.Now-game.LoadedSaveTimestamp).TotalMilliseconds+1)
                throw new InvalidDataException("Invalid load duration.");
            var job = Session.Open(DirectoryPath,game,counter,elapsed,Mode,Completed,Problem);
            if (job==null) return;
            session=job;
            Status="running";
            job.Start();
        }
        catch(Exception e) { End(); Problem("recovery.error",e); }
    }

    private void Completed() => Status = "done";

    private void Problem(string key,Exception error)
    {
        Status = key;
        Console.WriteLine("[Aurora] Offline progress paused: "+error.GetType().Name+" "+error.Message);
    }

    private void Advance()
    {
        if (session is not {Running:true} job) return;
        if (main?.State is not IGameState state || !ReferenceEquals(state.Game,job.Game))
        {
            End();
            return;
        }
        job.Advance();
    }

    private void Poll()
    {
        Advance();
        DrawProgress();
    }

    private void End()
    {
        session?.Dispose();
        session=null;
    }

    private void Unhook()
    {
        if (GodotObject.IsInstanceValid(main))
        {
            main!.StateChanged -= Changed;
            main.TreeExiting -= Unhook;
        }
        main=null;
        End();
    }

    private void Stop()
    {
        if (stopped) return;
        stopped=true;
        tree.NodeAdded -= Added;
        tree.ProcessFrame -= Poll;
        tree.PhysicsFrame -= Advance;
        tree.Root.TreeExiting -= Stop;
        Unhook();
        if (ReferenceEquals(AppDomain.CurrentDomain.GetData(owner),claim)) AppDomain.CurrentDomain.SetData(owner,null);
        display.Hide();
        Current=null;
    }

    private void DrawProgress() => display.Draw(session);
}
