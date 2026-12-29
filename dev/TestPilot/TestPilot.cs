// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using Pawns.Api;

namespace TestPilot;

/// <summary>
/// Runs a test script inside the game without the real mouse or keyboard, so the game can sit behind other windows.
/// Drop a file named ui.cmd into PawnsModLoader/commands/, one step per line:
///   out FILE           where to write what happened (first line)
///   click X Y [right|double|shift]    press at a window pixel
///   click "TEXT" [N]   press the Nth visible control whose text contains TEXT
///   move X Y | drag X Y X2 Y2 | scroll X Y up|down [N]
///   key NAME           such as Escape, M, Ctrl+Z
///   type TEXT | wait SECONDS | shot FILE.png
///   until "TEXT" [SECONDS] | gone "TEXT" [SECONDS]   wait until a text shows, or is gone (30 s at most if not given)
///   texts [FILTER]     list visible text with its place
///   size W H           resize the window
/// "done" is written to the out file at the end.
/// </summary>
public sealed class TestPilotMod : IPawnsMod
{
    static PawnsLog? log;
    static readonly StringBuilder report = new();
    static Task running = Task.CompletedTask;

    public void OnLoad(PawnsModContext context)
    {
        log = context.Log;
        // The game polls the real mouse in places; give it the scripted one, so the person at the PC can't disturb a test.
        // Only once a script has run: until then the game keeps the real mouse, so Test Pilot can stay switched on.
        void Replace(Type type, string method, string with, params Type[] args)
        {
            var target = AccessTools.Method(type, method, args);
            if (target == null) log!.Warn($"{type.Name}.{method} not found");
            else context.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(TestPilotMod), with));
        }
        Replace(typeof(CanvasItem), nameof(CanvasItem.GetGlobalMousePosition), nameof(GlobalMouse));
        Replace(typeof(CanvasItem), nameof(CanvasItem.GetLocalMousePosition), nameof(LocalMouse));
        Replace(typeof(Viewport), nameof(Viewport.GetMousePosition), nameof(ViewportMouse));
        Replace(typeof(Input), nameof(Input.IsMouseButtonPressed), nameof(MouseHeld), typeof(MouseButton));
        PawnsCommands.Register("ui", script => running = Run(script, running));
    }

    static SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    static Window Root => Tree.Root;

    static async Task Run(string script, Task before)
    {
        await before;
        driving = true;
        report.Clear();
        string? outFile = null;
        foreach (string raw in script.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int space = line.IndexOf(' ');
            string verb = space < 0 ? line : line[..space], rest = space < 0 ? "" : line[(space + 1)..].Trim();
            try
            {
                if (verb == "out") outFile = rest;
                else await Step(verb, rest);
            }
            catch (Exception e)
            {
                report.AppendLine($"FAILED {line}: {e.Message}");
            }
        }
        report.AppendLine("done");
        if (outFile != null) File.WriteAllText(outFile, report.ToString());
        else log?.Info(report.ToString());
    }

    static async Task Step(string verb, string rest)
    {
        string[] w = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (verb)
        {
            case "click":
                Vector2 at;
                string how = "";
                if (rest.StartsWith('"'))
                {
                    int end = rest.IndexOf('"', 1);
                    string text = rest[1..end];
                    string after = rest[(end + 1)..].Trim();
                    int nth = int.TryParse(after, out int n) ? n : 1;
                    if (Find(text, nth) is not { } found) throw new Exception("no visible text like that");
                    at = found;
                }
                else
                {
                    at = new Vector2(Num(w[0]), Num(w[1]));
                    how = w.Length > 2 ? w[2] : "";
                }
                await Click(at, how);
                break;
            case "move": await Move(new Vector2(Num(w[0]), Num(w[1])), 0); break;
            case "drag":
                Vector2 from = new(Num(w[0]), Num(w[1])), to = new(Num(w[2]), Num(w[3]));
                await Move(from, 0);
                Button(from, MouseButton.Left, true);
                await Frames(2);
                for (int i = 1; i <= 12; i++) await Move(from.Lerp(to, i / 12f), MouseButtonMask.Left);
                Button(to, MouseButton.Left, false);
                await Frames(2);
                break;
            case "scroll":
                Vector2 place = new(Num(w[0]), Num(w[1]));
                MouseButton wheel = w[2] == "up" ? MouseButton.WheelUp : MouseButton.WheelDown;
                await Move(place, 0);
                for (int i = 0; i < (w.Length > 3 ? (int)Num(w[3]) : 1); i++)
                {
                    Button(place, wheel, true);
                    Button(place, wheel, false);
                    await Frames(2);
                }
                break;
            case "key":
                var key = new InputEventKey();
                string name = rest;
                if (name.StartsWith("Ctrl+")) { key.CtrlPressed = true; name = name[5..]; }
                if (name.StartsWith("Shift+")) { key.ShiftPressed = true; name = name[6..]; }
                key.Keycode = key.PhysicalKeycode = OS.FindKeycodeFromString(name);
                key.Pressed = true;
                Input.ParseInputEvent(key);
                await Frames(3);
                var up = (InputEventKey)key.Duplicate();
                up.Pressed = false;
                Input.ParseInputEvent(up);
                await Frames(2);
                break;
            case "type":
                foreach (char c in rest)
                {
                    Input.ParseInputEvent(new InputEventKey { Unicode = c, Pressed = true });
                    Input.ParseInputEvent(new InputEventKey { Unicode = c, Pressed = false });
                }
                await Frames(2);
                break;
            case "wait": await Tree.ToSignal(Tree.CreateTimer(Num(w[0]), true, false, true), SceneTreeTimer.SignalName.Timeout); break;
            case "until" or "gone":
            {
                int end = rest.IndexOf('"', 1);
                string text = rest[1..end], after = rest[(end + 1)..].Trim();
                ulong stop = Time.GetTicksMsec() + (ulong)((after.Length > 0 ? Num(after) : 30) * 1000);
                while (Find(text, 1) != null != (verb == "until"))
                {
                    if (Time.GetTicksMsec() > stop) throw new Exception("gave up waiting");
                    await Frames(3);
                }
                break;
            }
            case "shot":
                await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using (Image image = Root.GetTexture().GetImage())
                {
                    Error error = rest.EndsWith(".jpg") ? image.SaveJpg(rest, 0.85f) : image.SavePng(rest);
                    report.AppendLine($"shot {rest} {image.GetWidth()}x{image.GetHeight()} {error}");
                }
                break;
            case "texts":
                foreach ((string text, Rect2 box, Control control) in Visible())
                    if (rest.Length == 0 || text.Contains(rest, StringComparison.OrdinalIgnoreCase))
                        report.AppendLine($"{box.GetCenter().X:0},{box.GetCenter().Y:0} {control.GetType().Name}: {text.Replace('\n', '|')}");
                break;
            case "focus": report.AppendLine($"window focused: {Root.HasFocus()}, hovered: {Root.GuiGetHoveredControl()?.GetPath()}"); break;
            case "size": Root.Mode = Window.ModeEnum.Windowed; Root.Size = new Vector2I((int)Num(w[0]), (int)Num(w[1])); await Frames(5); break;
            default: throw new Exception("unknown step");
        }
    }

    static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
    }

    static Vector2 mouse;
    static readonly HashSet<MouseButton> held = new();
    static bool driving;   // a script has run in this game: the scripted mouse stands in for the real one from now on

    static Vector2 InRoot => Root.GetFinalTransform().AffineInverse() * mouse;

    static bool GlobalMouse(CanvasItem __instance, ref Vector2 __result)
    {
        if (!driving || __instance.GetViewport() != Root) return true;
        __result = __instance.GetCanvasTransform().AffineInverse() * InRoot;
        return false;
    }

    static bool LocalMouse(CanvasItem __instance, ref Vector2 __result)
    {
        if (!driving || __instance.GetViewport() != Root) return true;
        __result = __instance.GetGlobalTransformWithCanvas().AffineInverse() * InRoot;
        return false;
    }

    static bool ViewportMouse(Viewport __instance, ref Vector2 __result)
    {
        if (!driving || __instance != Root) return true;
        __result = InRoot;
        return false;
    }

    static bool MouseHeld(MouseButton button, ref bool __result)
    {
        if (!driving) return true;
        __result = held.Contains(button);
        return false;
    }

    static void Send(InputEvent e)
    {
        Input.ParseInputEvent(e);
        Input.FlushBufferedEvents();   // now, so the event and the polled button state change in the same frame
    }

    static async Task Move(Vector2 to, MouseButtonMask held)
    {
        Send(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - mouse, ButtonMask = held });
        mouse = to;
        await Frames(2);
    }

    static void Button(Vector2 at, MouseButton button, bool pressed, string how = "")
    {
        if (pressed) held.Add(button);
        else held.Remove(button);
        MouseButtonMask mask = button switch { MouseButton.Left => MouseButtonMask.Left, MouseButton.Right => MouseButtonMask.Right, _ => (MouseButtonMask)0 };
        Send(new InputEventMouseButton
        {
            Position = at, GlobalPosition = at, ButtonIndex = button, Pressed = pressed, ButtonMask = pressed ? mask : 0,
            DoubleClick = how == "double" && pressed, ShiftPressed = how == "shift", Factor = 1,
        });
    }

    static async Task Click(Vector2 at, string how)
    {
        await Move(at, 0);
        MouseButton button = how == "right" ? MouseButton.Right : MouseButton.Left;
        Button(at, button, true, how == "double" ? "" : how);
        if (how == "hold") await Tree.ToSignal(Tree.CreateTimer(0.8, true, false, true), SceneTreeTimer.SignalName.Timeout);
        await Frames(3);
        Button(at, button, false, how);
        await Frames(2);
        if (how != "double") return;
        Button(at, button, true, how);
        await Frames(2);
        Button(at, button, false, how);
        await Frames(2);
    }

    static Vector2? Find(string text, int nth)
    {
        foreach ((string shown, Rect2 box, _) in Visible())
            if (shown.Contains(text, StringComparison.OrdinalIgnoreCase) && --nth == 0) return box.GetCenter();
        return null;
    }

    /// <summary>Every control showing text, with its place in window pixels.</summary>
    static IEnumerable<(string, Rect2, Control)> Visible()
    {
        var nodes = new Stack<Node>();
        nodes.Push(Root);
        Vector2 window = Root.Size;
        while (nodes.Count > 0)
        {
            Node node = nodes.Pop();
            for (int i = node.GetChildCount(true) - 1; i >= 0; i--) nodes.Push(node.GetChild(i, true));
            if (node is not Control control || !control.IsVisibleInTree()) continue;
            string? text = control switch
            {
                Godot.Button b => b.Text,
                Label l => l.Text,
                RichTextLabel r => r.GetParsedText(),
                LineEdit e => e.Text.Length > 0 ? e.Text : e.PlaceholderText,
                _ => control.GetType().GetProperty("Text")?.GetValue(control) as string ?? control.GetType().GetProperty("Value")?.GetValue(control) as string,
            };
            if (string.IsNullOrWhiteSpace(text)) continue;
            Rect2 box = control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size);
            box = Root.GetFinalTransform() * box;
            Vector2 c = box.GetCenter();
            if (c.X < 0 || c.Y < 0 || c.X > window.X || c.Y > window.Y) continue;
            yield return (text, box, control);
        }
    }
}
