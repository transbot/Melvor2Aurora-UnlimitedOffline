using System;
using System.IO;

namespace Aurora.Features;

internal enum Limit { Unlimited = -1, Game = 0, Week = 7, Month = 30, Season = 90 }

/// <summary>One load, one worker at a time. Only observed whole ticks spend time.</summary>
internal sealed class Plan
{
    internal const int SegmentDays = 7;
    internal static readonly double SegmentMs = TimeSpan.FromDays(SegmentDays).TotalMilliseconds;
    internal static readonly double LongestMs = (DateTime.MaxValue - DateTime.UnixEpoch).TotalMilliseconds;
    internal double CoveredMs { get; }
    internal long TotalTicks { get; }
    internal long RemainingTicks { get; private set; }
    internal double RemainingMs => RemainingTicks * step;
    internal bool Waiting => requested != 0;
    private readonly double step;
    private long requested;

    internal Plan(double fresh, double cap, Limit option, double debt, double interval)
    {
        if (!Valid(fresh) || !Valid(cap) || cap <= 0 || !Valid(debt) || !Enum.IsDefined(option) ||
            !double.IsFinite(interval) || interval <= 0 || interval > cap)
            throw new InvalidDataException("Invalid clock or option.");
        double allowed = option switch
        {
            Limit.Game => cap,
            Limit.Unlimited => fresh,
            _ => Math.Max(cap, TimeSpan.FromDays((int)option).TotalMilliseconds)
        };
        CoveredMs = Math.Min(fresh, allowed);
        step = interval;
        double sum = CoveredMs + debt;
        if (!Valid(sum)) throw new InvalidDataException("Invalid duration.");
        TotalTicks = RemainingTicks = Ticks(sum);
    }

    internal static bool Valid(double ms) => double.IsFinite(ms) && ms >= 0 && ms <= LongestMs;
    private long Ticks(double ms) => checked((long)Math.Floor(ms/step + 1e-7));

    // The game already dispatched the first slice before StateChanged.
    internal void ObserveInitial(double ms)
    {
        if (Waiting || RemainingTicks != TotalTicks || !Valid(ms) || ms <= 0)
            throw new InvalidOperationException("Unexpected initial work.");
        requested = Ticks(ms);
        if (!Waiting || requested > RemainingTicks) throw new InvalidDataException("Invalid initial duration.");
    }

    internal double Begin(double max)
    {
        if (Waiting || RemainingTicks == 0 || !Valid(max) || max < step)
            throw new InvalidOperationException("Worker not ready.");
        double budget = Math.Min(max, SegmentMs);
        // Leave a fractional step below the cap. The native double accumulator
        // can stop one iteration early at an exact tick boundary.
        long capacity = Math.Max(1,Ticks(budget - step * 0.5));
        requested = Math.Min(capacity, RemainingTicks);
        return Math.Min(budget, (requested + 0.25) * step);
    }

    internal void Refused() => requested = 0;

    internal void Complete(double observed)
    {
        if (!Waiting || !Valid(observed)) throw new InvalidOperationException("Missing receipt.");
        long spent = checked((long)Math.Round(observed/step));
        if (spent <= 0 || spent > requested || spent > RemainingTicks)
            throw new InvalidDataException("Invalid worker receipt.");
        RemainingTicks -= spent;
        requested = 0;
    }
}
