using System;
using GamesByMalcs.Melvor2;
using Godot;

namespace Aurora.Features;

internal sealed class Feature
{
    private static readonly Limit[] Choices = [Limit.Unlimited, Limit.Week, Limit.Month, Limit.Season, Limit.Game];
    private readonly OptionButton select;
    private readonly Words text;
    private readonly Label status;
    private readonly Label report;

    internal Feature(Sheet sheet, Action<Action<Game>> invoke)
    {
        text=sheet.Text;
        var settings=sheet.Card();
        settings.AddChild(Sheet.Caption(text["limit"],Sheet.Gold));
        select=Sheet.Choice("OfflineLimit");
        foreach (var mode in Choices)
            select.AddItem(mode switch
            {
                Limit.Unlimited => text["unlimited"],
                Limit.Game => text["base"],
                _ => text.Format("days",(int)mode)
            });
        select.ItemSelected+=index=>
        {
            if (index>=0 && index<Choices.Length && !select.Disabled)
                invoke(_=>Runtime.Current?.Configure(Choices[index]));
        };
        settings.AddChild(select);
        status=Sheet.Caption("",Sheet.Mint);
        settings.AddChild(status);
        report=Sheet.Caption("");
        settings.AddChild(report);
        var details=sheet.Card();
        details.AddChild(Sheet.Caption(text["hint"]));
        details.AddChild(new HSeparator());
        details.AddChild(Sheet.Caption(text["checkpoint"],Sheet.Muted));
    }

    internal void Refresh(Game game)
    {
        var runtime=Runtime.Current;
        if (runtime==null) return;
        int index=Array.IndexOf(Choices,runtime.Mode);
        if (select.Selected!=index) select.Select(index);
        select.Disabled=runtime.Busy || !runtime.Configurable;
        status.Text=text[runtime.Status];
        status.AddThemeColorOverride("font_color",runtime.Status.EndsWith(".error",StringComparison.Ordinal) ? Sheet.Gold : Sheet.Mint);
        var job=runtime.Progress;
        report.Visible=job!=null && ReferenceEquals(job.Game,game);
        if (report.Visible && job!=null) report.Text=ProgressDisplay.Describe(job,text);
    }
}
