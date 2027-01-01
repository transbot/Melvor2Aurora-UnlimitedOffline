using System;
using System.Collections.Generic;
using System.IO;
using Aurora.Features;

internal static class Logic
{
    static int passed, failed;
    static readonly double Day = TimeSpan.FromDays(1).TotalMilliseconds;
    static readonly Guid slot = Guid.NewGuid();
    static readonly long stamp = new DateTime(2026, 12, 3, 2, 1, 0, DateTimeKind.Utc).Ticks;
    static readonly string proof = new string('A',64);
    static void Test(string name, Action action)
    {
        try { action(); ++passed; }
        catch (Exception e) { ++failed; Console.WriteLine("FAIL " + name + " " + e.Message); }
    }
    static void Need(bool ok) { if (!ok) throw new Exception("assertion"); }
    static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException or InvalidOperationException or OverflowException) { return; }
        throw new Exception("unexpected success");
    }

    static int Main()
    {
        Test("elapsed versus remaining rounding", () =>
        {
            Need(ClockText.Remaining(0.05)=="1s" && ClockText.Remaining(59.01)=="01:00");
            Need(ClockText.Remaining(3599.1)=="1:00:00" && ClockText.Remaining(86399.1)=="1d 00:00:00");
            Need(ClockText.Elapsed(59.999)=="59s" && ClockText.Elapsed(86400)=="1d 00:00:00");
            Need(ClockText.Remaining(double.NaN)=="—" && ClockText.Remaining(-1)=="—");
        });
        Test("overall progress distinguishes native and total time across all languages", () =>
        {
            Need(new Words("zh_CN").Format("progress",1,2,3).StartsWith("总进度"));
            Need(new Words("en_GB").Format("progress",1,2,3).StartsWith("Overall"));
            Need(ClockText.Elapsed(86400,new Words("zh_CN"))=="1 天 00:00:00");
            Need(ClockText.Remaining(3.1,new Words("zh_TW"))=="4 秒");
            Need(ClockText.Remaining(0.3,new Words("ja_JP"))=="1秒");
            foreach(var code in Words.Locales)
            {
                var t=new Words(code);
                Need(t.Format("clock.day",1).Contains('1'));
                Need(t.Format("clock.second",4).Contains('4'));
                Need(!string.IsNullOrWhiteSpace(t["estimating"]));
            }
        });
        var dir=Path.Combine(Path.GetTempPath(),"aurora-logic-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Test("game option preserves cap", () => Need(new Plan(9*Day,Day,Limit.Game,0,50).CoveredMs==Day));
            Test("7d never reduces a larger native cap", () => Need(new Plan(19*Day,9*Day,Limit.Week,0,50).CoveredMs==9*Day));
            Test("finite upper bounds", () =>
            {
                foreach(var n in new[]{7,30,90})
                    Need(new Plan(100*Day,Day,(Limit)n,0,50).CoveredMs==n*Day);
            });
            Test("no invented time below cap", () => Need(new Plan(1200,Day,Limit.Unlimited,0,50).CoveredMs==1200));
            Test("no calendar ceiling", () => Need(new Plan(5000*Day,Day,Limit.Unlimited,0,50).CoveredMs==5000*Day));
            Test("saved tail is separate from new cap", () =>
            {
                var p=new Plan(8*Day,Day,Limit.Week,2*Day,1000d/60);
                Need(p.CoveredMs==7*Day && p.TotalTicks==9*86400L*60);
            });
            Test("guard invalid clocks", () =>
            {
                foreach(double bad in new[]{double.NaN,double.PositiveInfinity,-1.0,double.MaxValue})
                {
                    Reject(()=>new Plan(bad,Day,Limit.Unlimited,0,50));
                    Reject(()=>new Plan(0,Day,Limit.Unlimited,bad,50));
                    Reject(()=>new Plan(Day,bad,Limit.Unlimited,0,50));
                    Reject(()=>new Plan(Day,Day,Limit.Unlimited,0,bad));
                }
                Reject(()=>new Plan(Day,Day,(Limit)365,0,50));
                Reject(()=>new Plan(Day,Day,Limit.Unlimited,0,0));
                Reject(()=>new Plan(Day,0,Limit.Unlimited,0,50));
            });
            Test("whole ticks and single-use receipts", () =>
            {
                foreach(int hz in new[]{20,30,60,120})
                {
                    double dt=1000d/hz;
                    var plan=new Plan(90*Day+dt*.4,Day,Limit.Unlimited,0,dt);
                    Need(plan.TotalTicks==90L*86400*hz);
                    long count=0;
                    while (plan.RemainingTicks>0)
                    {
                        double cap=Day*7;
                        var request=plan.Begin(cap);
                        Need(request<=cap && request>=dt);
                        Reject(()=>plan.Begin(cap));
                        long ticks=(long)Math.Floor(request/dt);
                        plan.Complete(ticks*dt);
                        count+=ticks;
                        Reject(()=>plan.Complete(ticks*dt));
                    }
                    Need(count==plan.TotalTicks && plan.RemainingMs==0);
                    Reject(()=>plan.Begin(Day));
                }
            });
            Test("refused worker leaves debt", () =>
            {
                var plan=new Plan(10*Day,Day,Limit.Unlimited,0,50);
                plan.Begin(Day);
                plan.Refused();
                Need(plan.RemainingMs==10*Day);
                plan.Begin(Day);
                Reject(()=>plan.Complete(double.NaN));
                Reject(()=>plan.Complete(2*Day));
                plan.Complete(Day-50);
                Need(plan.RemainingMs==9*Day+50);
            });
            Test("settings are durable and unknown versions stay intact", () =>
            {
                var file=Path.Combine(dir,"settings.json");
                Need(Storage.ReadLimit(file)==Limit.Unlimited);
                Storage.SetLimit(file,Limit.Month);
                Need(Storage.ReadLimit(file)==Limit.Month);
                File.WriteAllText(file,"{\"Version\":9,\"Mode\":0}");
                Reject(()=>Storage.ReadLimit(file));
                Reject(()=>Storage.SetLimit(file,Limit.Week));
                Need(File.ReadAllText(file).Contains(":9"));
            });
            Test("interruption on either side of save", () =>
            {
                using (var journal=new Journal(dir,slot))
                {
                    Need(journal.Resume(stamp,()=>proof)==0);
                    journal.Prepare(stamp,0,6*Day,proof);
                }
                using var next=new Journal(dir,slot);
                Need(next.Resume(stamp,()=>throw new Exception("must not infer commit"))==0);
                Need(next.Resume(stamp+1,()=>proof)==6*Day);
                Reject(()=>next.Resume(stamp+2,()=>new string('B',64)));
                Reject(()=>next.Commit(stamp+1,6*Day));
                Need(next.Resume(stamp+1,()=>proof)==6*Day);
                Reject(()=>next.Resume(stamp,()=>proof));
                next.Prepare(stamp+1,6*Day,2*Day,proof);
                Need(next.Resume(stamp+1,()=>proof)==6*Day);
                Need(next.Resume(stamp+3,()=>proof)==2*Day);
                Reject(()=>next.Commit(stamp+3,2*Day));
                next.Prepare(stamp+3,2*Day,0,proof);
                next.Commit(stamp+4,0);
                Need(next.Resume(stamp+4,()=>proof)==0 && next.Resume(stamp+5,()=>proof)==0);
                Reject(()=>next.Resume(stamp+3,()=>proof));
            });
            Test("finished after a write gap does not poison future visits", () =>
            {
                using var j=new Journal(dir,Guid.NewGuid());
                j.Prepare(stamp,0,0,proof);
                Need(j.Resume(stamp+1,()=>proof)==0);
                Need(j.Resume(stamp+2,()=>new string('F',64))==0);
                Reject(()=>j.Resume(stamp,()=>proof));
            });
            Test("same stamp with another save body cannot collect old debt", () =>
            {
                using var j=new Journal(dir,Guid.NewGuid());
                j.Prepare(stamp,0,Day,proof);
                j.Commit(stamp+1,Day);
                Reject(()=>j.Resume(stamp+1,()=>new string('D',64)));
                Need(j.Resume(stamp+1,()=>proof)==Day);
                j.Prepare(stamp+1,Day,0,new string('B',64));
                Reject(()=>j.Resume(stamp+1,()=>new string('B',64)));
                Need(j.Resume(stamp+1,()=>proof)==Day);
            });
            Test("cannot invent a previous balance or replace an unsettled job", () =>
            {
                using var j=new Journal(dir,Guid.NewGuid());
                Reject(()=>j.Prepare(stamp,Day,0,proof));
                j.Prepare(stamp,0,Day,proof);
                j.Commit(stamp+1,Day);
                Reject(()=>j.Prepare(stamp+1,0,0,proof));
                Reject(()=>j.Prepare(stamp+2,0,0,proof));
            });
            Test("duplicate JSON keys are ambiguous", () =>
            {
                var file=Path.Combine(dir,"ambiguous.json");
                File.WriteAllText(file,"{\"Version\":1,\"Mode\":7,\"Mode\":-1}");
                Reject(()=>Storage.ReadLimit(file));
            });
            Test("separate characters and single writer", () =>
            {
                using var a=new Journal(dir,slot);
                Reject(()=>{using var b=new Journal(dir,slot);});
                using var c=new Journal(dir,Guid.NewGuid());
                Need(c.Resume(stamp,()=>proof)==0);
                Reject(()=>{using var bad=new Journal(dir,Guid.Empty);});
            });
            Test("damaged checkpoints block replay", () =>
            {
                var id=Guid.NewGuid();
                using var j=new Journal(dir,id);
                j.Prepare(stamp,0,Day,proof);
                string data=File.ReadAllText(j.Path);
                File.WriteAllText(j.Path,data.Replace(proof,new string('C',64)));
                Reject(()=>j.Resume(stamp+1,()=>proof));
                File.WriteAllText(j.Path,"{");
                Reject(()=>j.Resume(stamp,()=>proof));
                Reject(()=>j.Prepare(stamp,0,1,proof));
                Need(File.ReadAllText(j.Path)=="{");
            });
        }
        finally { Directory.Delete(dir,true); }
        Console.WriteLine($"Offline logic: {passed} passed, {failed} failed");
        return failed==0 && passed>=19?0:1;
    }
}
