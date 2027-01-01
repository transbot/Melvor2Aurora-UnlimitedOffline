using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Core;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.OfflineProgress;
using GamesByMalcs.Melvor2.Localization;
using GamesByMalcs.Melvor2.Modals;
using GamesByMalcs.Melvor2.Modifiers;
using GamesByMalcs.Melvor2.OfflineProgress;
using GamesByMalcs.Melvor2.Saves;

namespace Aurora.Features;

/// <summary>Progress is owned by the native worker. Commit on the game thread only.</summary>
internal sealed class Session : IDisposable
{
    private readonly Guid slot;
    private readonly ProgressCounter counter;
    private readonly Journal journal;
    private readonly Plan plan;
    private readonly Action done;
    private readonly Action<string,Exception> problem;
    private readonly double interval;
    private long anchor;
    private double previous;
    private bool accepting;
    private bool disposed;
    private Boost? boost;
    private ModifierSystem? modifiers;

    private readonly System.Diagnostics.Stopwatch watch=System.Diagnostics.Stopwatch.StartNew();
    internal double AgeSeconds => watch.Elapsed.TotalSeconds;
    internal Game Game { get; }
    internal bool Running { get; private set; } = true;
    internal double CoveredMs { get; private set; }
    internal double TotalMs => plan.TotalTicks * interval;
    internal double DoneMs => Math.Clamp(TotalMs - plan.RemainingMs +
        (Running && plan.Waiting ? counter.GetProgress().Current : 0),0,TotalMs);

    private sealed class Boost : INamedObject
    {
        public ILocalizedString DisplayName { get; } = new LocalizedString("Aurora");
    }

    private Session(Game game, ProgressCounter clock, Guid id, long stamp, Journal book, Plan budget,
        double debt,Action complete,Action<string,Exception> fail)
    {
        Game=game;
        counter=clock;
        slot=id;
        anchor=stamp;
        journal=book;
        plan=budget;
        previous=debt;
        done=complete;
        problem=fail;
        interval=Constants.TickInterval;
        CoveredMs=plan.CoveredMs;
    }

    private static Guid ActiveSlot() =>
        typeof(SaveManager).GetProperty("ActiveSaveId", BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)
            ?.GetValue(null) is Guid value && value!=Guid.Empty
            ? value : throw new InvalidDataException("No local slot.");

    private static long SavedStamp() =>
        SaveManager.ActiveLocalSaveTimestamp?.ToUniversalTime().Ticks ?? throw new InvalidDataException("No local save.");

    internal static Session? Open(string dir, Game game, ProgressCounter counter, double elapsed, Limit mode,
        Action done, Action<string,Exception> failed)
    {
        Guid id=ActiveSlot();
        long stamp=game.LoadedSaveTimestamp.ToUniversalTime().Ticks;
        var journal=new Journal(dir,id);
        try
        {
            // The game freezes this request's maximum before starting its worker.
            // Live modifiers may have changed by the time this callback is raised.
            bool initial=game.Flags.IsOffline;
            double cap=initial ? counter.GetProgress().Max : game.OfflineProgress.Component.MaxOfflineTime;
            if (initial && (!Plan.Valid(cap) || cap<=0 || cap>elapsed+0.001))
                throw new InvalidDataException("Unexpected initial worker.");
            if (!initial && elapsed>0) throw new InvalidDataException("Missing initial worker.");
            double debt=journal.Resume(stamp,()=>StoredDigest(id,stamp));
            var plan=new Plan(elapsed,cap,mode,debt,Constants.TickInterval);
            if (debt==0 && plan.CoveredMs<=cap)
            {
                journal.Dispose();
                return null;
            }
            if (stamp!=SavedStamp()) throw new InvalidDataException("Loaded save differs from local slot.");
            if (initial) plan.ObserveInitial(cap);
            return new Session(game,counter,id,stamp,journal,plan,debt,done,failed);
        }
        catch { journal.Dispose(); throw; }
    }

    internal void Start()
    {
        Game.OfflineProgress.SnapshotModalRequested+=OnSummary;
        accepting=plan.Waiting;
    }

    private void VerifySlot()
    {
        if (slot!=ActiveSlot() || anchor!=SavedStamp() || !Game.IsSaveLoaded || Game.Flags.IsOffline ||
            interval!=Constants.TickInterval)
            throw new InvalidOperationException("Character or clock changed.");
    }

    internal void Advance()
    {
        if (!Running || disposed || Game.Flags.IsOffline) return;
        try
        {
            // Native completion clears IsOffline and raises the receipt synchronously.
            // A later frame without one cannot safely repeat or advance this slice.
            if (accepting || plan.Waiting)
                throw new InvalidDataException("Native worker ended without a matching receipt.");
            VerifySlot();
            ExtendRequestLimit();
            double ms=plan.Begin(Game.OfflineProgress.Component.MaxOfflineTime);
            accepting=true;
            Game.RequestOfflineHours(TimeSpan.FromMilliseconds(ms).TotalHours);
            if (!Game.Flags.IsOffline && plan.Waiting)
            {
                accepting=false;
                plan.Refused();
                throw new InvalidOperationException("Native worker did not accept request.");
            }
        }
        catch(Exception e) { Fail(e); }
    }

    private void OnSummary(object? sender, ModalRequestedEventArgs args)
    {
        if (!Running || !accepting || !plan.Waiting || Game.Flags.IsOffline ||
            !ReferenceEquals(sender,Game.OfflineProgress) || args.Modal is not QueuedOfflineSnapshotModal receipt) return;
        accepting=false;
        try
        {
            VerifySlot();
            var clock=counter.GetProgress();
            if (!Plan.Valid(receipt.OfflineTime) || Math.Abs(receipt.OfflineTime-clock.Max)>0.001 ||
                Math.Abs(clock.Max-clock.Current)>=interval)
                throw new InvalidDataException("Worker receipt mismatch.");
            plan.Complete(clock.Current);
            ReleaseLimit();
            double next=plan.RemainingMs;
            // Prepare before the game's atomic local save. Only acknowledge the
            // next interval after the game has returned with a new save header.
            journal.Prepare(anchor,previous,next,PendingDigest());
            Game.LocalSave();
            if (slot!=ActiveSlot()) throw new InvalidOperationException("Character changed.");
            long saved=SavedStamp();
            journal.Commit(saved,next);
            anchor=saved;
            previous=next;
            if (plan.RemainingTicks==0)
            {
                Dispose();
                done();
            }
        }
        catch(Exception e) { Fail(e); }
    }

    // Never write game data ourselves. Hash the native writer's payload only
    // to reconcile an interrupted acknowledgement, excluding the changing header.
    private string PendingDigest()
    {
        using var bytes=new MemoryStream();
        using var writer=new SaveWriter(bytes,Game.GetSaveHeader(slot).Version,null,Game.Data);
        writer.Write(Game);
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(sizeof(int),(int)bytes.Length-sizeof(int))));
    }

    private static string StoredDigest(Guid id,long stamp)
    {
        using var bytes=new MemoryStream(Convert.FromBase64String(SaveManager.GetLocalSaveStringFromActiveId()));
        using var input=new BrotliStream(bytes,CompressionMode.Decompress);
        using var reader=new SaveReader(input);
        var header=reader.Read<SaveHeader>();
        if (header.UUID!=id || header.Timestamp.ToUniversalTime().Ticks!=stamp)
            throw new InvalidDataException("Unexpected save header.");
        return Convert.ToHexString(SHA256.HashData(input));
    }

    // Requests are bounded for checkpointing. No speed, XP, loot or other
    // gameplay modifier changes; the original limit is restored after every slice.
    private void ExtendRequestLimit()
    {
        double cap=Game.OfflineProgress.Component.MaxOfflineTime;
        double missing=Math.Min(Plan.SegmentMs,plan.RemainingMs+interval)-cap;
        if (missing<=0 || !Game.Entities.TryGetObjectById("MelvorBase:Farming",out var entity) ||
            entity is not FarmingEntity farm) return;
        var local=Game.OfflineProgress;
        using var data=JsonSerializer.SerializeToDocument(new
        {
            Global=Array.Empty<object>(),
            Component=new[] { new
            {
                Stat=new { StatsType="MelvorBase:OfflineProgress", Name="FlatOfflineTime" },
                LocalContext=new { Component=new { Entity=local.Id, Component=local.Component.Id } },
                Value=missing
            }}
        });
        modifiers=farm.Passive.Modifiers;
        boost=new Boost();
        modifiers.AddOrUpdate(boost,new ModifierValues(Game.Data,data.RootElement));
    }

    private void ReleaseLimit()
    {
        if (boost==null) return;
        modifiers?.Remove(boost);
        boost=null;
        modifiers=null;
    }

    private void Fail(Exception error)
    {
        Dispose();
        problem("recovery.error",error);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        Running=false;
        Game.OfflineProgress.SnapshotModalRequested-=OnSummary;
        journal.Dispose();
        if (!Game.Flags.IsOffline) ReleaseLimit();
    }
}
