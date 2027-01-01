using System;
using Godot;

namespace Aurora.Features;

/// <summary>The native meter restarts on each request. This readout spans the entire load.</summary>
internal sealed class ProgressDisplay(SceneTree tree)
{
    private CanvasLayer? layer;
    private Label? readout;
    private Words? text;
    private string? locale;
    private ulong next;

    internal static string Describe(Session job, Words words)
    {
        var done=job.DoneMs;
        var total=job.TotalMs;
        return words.Format("progress",ClockText.Elapsed(done/1000,words),ClockText.Elapsed(total/1000,words),
            words.Percent(total>0 ? Math.Min(job.Running ? 0.999 : 1,done/total) : 0,1));
    }

    internal void Draw(Session? job)
    {
        if (job is not {Running:true}) { Hide(); return; }
        var now=Time.GetTicksMsec();
        if (layer!=null && now<next) return;
        next=now+200;
        var current=TranslationServer.GetLocale();
        if (text==null || current!=locale) { text=new Words(current); locale=current; }
        if (layer==null)
        {
            layer=new CanvasLayer { Name="AuroraOfflineProgress",Layer=120, ProcessMode=Node.ProcessModeEnum.Always };
            var bar=new PanelContainer { MouseFilter=Control.MouseFilterEnum.Ignore,AutoTranslateMode=Node.AutoTranslateModeEnum.Disabled };
            var background=new StyleBoxFlat
            {
                BgColor=new Color("0c1d30ee"), BorderColor=Sheet.Mint,BorderWidthTop=2,
                ContentMarginLeft=12,ContentMarginRight=12,ContentMarginTop=8,ContentMarginBottom=8
            };
            bar.AddThemeStyleboxOverride("panel",background);
            readout=Sheet.Caption("",Sheet.Mint);
            readout.HorizontalAlignment=HorizontalAlignment.Center;
            readout.MouseFilter=Control.MouseFilterEnum.Ignore;
            var font=new SystemFont {FontNames=["Segoe UI","Microsoft YaHei UI","Microsoft JhengHei UI","Yu Gothic UI","Malgun Gothic","Noto Sans"]};
            bar.Theme=new Theme { DefaultFont=font,DefaultFontSize=18 };
            tree.Root.AddChild(layer);
            layer.AddChild(bar);
            bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
            bar.GrowVertical=Control.GrowDirection.Begin;
            bar.AddChild(readout);
        }
        double done=job.DoneMs;
        double age=job.AgeSeconds;
        double eta=age>=1 && done>0 ? age*(job.TotalMs-done)/done : double.NaN;
        var remaining=double.IsFinite(eta) ? text.Format("eta",ClockText.Remaining(eta,text)) : text["estimating"];
        readout!.Text=Describe(job,text)+"   ·   "+remaining;
    }

    internal void Hide()
    {
        if (layer==null) return;
        if (GodotObject.IsInstanceValid(layer)) { layer.Hide(); layer.QueueFree(); }
        layer=null;
        readout=null;
    }
}
