using System;
using System.Linq;
using System.Threading;
using GamesByMalcs.Melvor2;
using Godot;

namespace Aurora.Features;

// The UI is attached to one scene tree. Permission to act is checked again on
// every button press because the save can change before a queued signal runs.
internal sealed class PanelHost
{
    private static int started;
    private readonly SceneTree tree;
    private readonly string id;
    private readonly Key shortcut;
    private readonly string ownerKey;
    private readonly Action close;
    private Main? main;
    private Sheet? sheet;
    private Feature? feature;
    private Game? source;
    private Control? previous;
    private ulong nextRefresh;
    private bool stopped;
    private bool held;
    private bool busy;
    private Game? pendingToggle;
    private Sheet? pendingClose;

    private PanelHost(SceneTree tree, string id, Key shortcut)
    {
        this.tree = tree;
        this.id = id;
        this.shortcut = shortcut;
        ownerKey = "Aurora.Panel.v1." + tree.GetInstanceId();
        close = () => Close(true);
    }

    internal static void Start(string id, Key shortcut)
    {
        if (Interlocked.Exchange(ref started, 1) != 0) return;
        Callable.From(() => Callable.From(() =>
        {
            if (Engine.GetMainLoop() is not SceneTree tree) { Interlocked.Exchange(ref started, 0); return; }
            var host = new PanelHost(tree, id, shortcut);
            if (Unavailable())
            {
                Console.WriteLine($"[Aurora] {id} inactive.");
                Interlocked.Exchange(ref started, 0);
                return;
            }
            tree.Root.TreeExiting += host.Stop;
            tree.ProcessFrame += host.Frame;
            tree.Root.WindowInput += host.OnInput;
        }).CallDeferred()).CallDeferred();
    }

    private static bool Unavailable() => Runtime.Current == null;

    private Game? Current()
    {
        if (!GodotObject.IsInstanceValid(main) || !main!.IsInsideTree() || main.IsQueuedForDeletion())
            main = tree.Root.GetChildren().OfType<Main>().FirstOrDefault(m => !m.IsQueuedForDeletion());
        if (main?.State is not IGameState state || state.Game is not { IsSaveLoaded: true } game ||
            game.Flags.IsOffline || Runtime.Current?.Busy == true) return null;
        return game;
    }

    // A single Escape can reach both the root and its focused popup.
    // Leave it to the popup and never replay that key from global key state.
    private bool PopupHasInput()
    {
        if (Window.GetFocusedWindow() is Popup { Visible: true }) return true;
        return tree.Root.GetEmbeddedSubwindows().Any(window => window is Popup || window.Exclusive);
    }

    private void OnInput(InputEvent input)
    {
        if (stopped || input is not InputEventKey key || !key.Pressed) return;
        if (key.Keycode != shortcut && (key.Keycode != Key.Escape || sheet == null)) return;
        if (key.Keycode == shortcut) held = true;
        if (key.Echo || key.AltPressed || key.CtrlPressed || key.MetaPressed || key.ShiftPressed) return;
        try
        {
            if (PopupHasInput() || Unavailable() || Current() is not Game active) return;
            if (key.Keycode == shortcut) pendingToggle = active;
            else pendingClose = sheet;
            tree.Root.SetInputAsHandled();
        }
        catch (Exception error) { Fail(error); }
    }

    private void Frame()
    {
        if (stopped) return;
        try
        {
            bool pressed = Input.IsKeyPressed(shortcut);
            bool toggle = pressed && !held && !Input.IsKeyPressed(Key.Ctrl) &&
                !Input.IsKeyPressed(Key.Alt) && !Input.IsKeyPressed(Key.Meta) && !Input.IsKeyPressed(Key.Shift) &&
                !PopupHasInput();
            var requested = pendingToggle;
            pendingToggle = null;
            bool cancel = pendingClose != null && ReferenceEquals(pendingClose, sheet);
            pendingClose = null;
            held = pressed;
            if (!toggle && requested == null && sheet == null) return;
            if (Unavailable()) { Stop(); return; }
            var game = Current();
            toggle |= requested != null && ReferenceEquals(requested, game);
            if (sheet != null && (game == null || !ReferenceEquals(game, source))) { Close(false); return; }
            if (sheet != null && (toggle || cancel)) { Close(true); return; }
            if (game == null) return;
            string locale = Words.Normalize(TranslationServer.GetLocale());
            if (sheet != null && sheet.Locale != locale)
            {
                Close(false);
                toggle = true;
            }
            if (sheet == null && toggle) Open(game, locale);
            if (sheet == null) return;
            sheet.Layout();
            ulong now = Time.GetTicksMsec();
            if (now < nextRefresh) return;
            nextRefresh = now + 800;
            feature!.Refresh(game);
        }
        catch (Exception error) { Fail(error); }
    }

    private void Open(Game game, string locale)
    {
        if (AppDomain.CurrentDomain.GetData(ownerKey) is Action dismiss) dismiss();
        previous = tree.Root.GuiGetFocusOwner();
        source = game;
        AppDomain.CurrentDomain.SetData(ownerKey, close);
        var opened = new Sheet(tree, id, shortcut, locale, close);
        sheet = opened;
        void Invoke(Action<Game> command)
        {
            if (busy || stopped || !ReferenceEquals(sheet, opened)) return;
            busy = true;
            try
            {
                if (!ReferenceEquals(game, Current())) { Close(false); return; }
                command(game);
                if (ReferenceEquals(sheet, opened) && ReferenceEquals(Current(), game)) feature?.Refresh(game);
            }
            catch (Exception error) { Fail(error); }
            finally { busy = false; }
        }
        feature = new Feature(opened, Invoke);
        nextRefresh = 0;
        opened.Focus();
    }

    private void Close(bool restore)
    {
        pendingToggle = null;
        pendingClose = null;
        if (ReferenceEquals(AppDomain.CurrentDomain.GetData(ownerKey), close))
            AppDomain.CurrentDomain.SetData(ownerKey, null);
        if (sheet == null) return;
        var old = sheet;
        sheet = null;
        source = null;
        feature = null;
        old.Close();
        if (restore && GodotObject.IsInstanceValid(previous) && previous!.IsInsideTree() &&
            !previous.IsQueuedForDeletion() && previous.IsVisibleInTree() && previous.FocusMode != Control.FocusModeEnum.None)
            previous.GrabFocus();
        previous = null;
    }

    private void Fail(Exception error)
    {
        Console.WriteLine($"[Aurora] {id} closed after {error.GetType().Name}: {error.Message}");
        Close(false);
    }

    private void Stop()
    {
        if (stopped) return;
        stopped = true;
        tree.ProcessFrame -= Frame;
        tree.Root.WindowInput -= OnInput;
        tree.Root.TreeExiting -= Stop;
        Close(false);
        Interlocked.Exchange(ref started, 0);
    }
}
