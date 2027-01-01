using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace ContactTracing.Testing;

// The pictures of both tours, written by the game itself, so that its window can stay hidden:
//   -tracing-tour-shots=C:\folder   every step goes to a file there, folder\name.png. Nothing is ever written over
//   -WindowSize=1920,1080           also the size of the pictures
// Without the folder a script outside grabs the screen while a step is held.
internal static class Shots
{
    private static string folder, wanted;
    private static int width, height, fitting, left;
    private static readonly List<Texture2D> row = new();

    internal static bool On => folder != null;
    internal static bool Written => wanted == null;
    // Why the last picture is not worth looking at.
    internal static string Fault { get; private set; }

    // Asked at every picture until the window has its size.
    internal static bool Ready()
    {
        if (folder == null)
        {
            if (!GenCommandLine.TryGetCommandLineArg("tracing-tour-shots", out string where)) return true;
            string[] size = GenCommandLine.TryGetCommandLineArg("WindowSize", out string given) ? given.Split(',') : new[] { "1920", "1080" };
            (folder, width, height) = (where, int.Parse(size[0]), int.Parse(size[1]));
            Directory.CreateDirectory(folder);
        }
        return Fits(width, height);
    }

    // Several in a row, one at each frame: name.png, name-2.png and so on.
    internal static void Take(string name, int count = 1) => (wanted, left, Fault) = (name, count, null);

    // Runs as long as the tour does.
    internal static IEnumerator Write()
    {
        var end = new WaitForEndOfFrame();
        while (true)
        {
            yield return end;
            if (wanted == null) continue;
            try
            {
                // Packing a picture takes longer than a frame, so that waits for the last one.
                row.Add(ScreenCapture.CaptureScreenshotAsTexture());
                if (--left > 0) continue;
                for (int i = 0; i < row.Count; i++) Save(row[i], i == 0 ? wanted : $"{wanted}-{i + 1}");
            }
            catch (Exception ex) { Fault = ex.Message; }
            foreach (var seen in row) UnityEngine.Object.Destroy(seen);
            row.Clear();
            wanted = null;
        }
    }

    private static void Save(Texture2D seen, string name)
    {
        string fault = (seen.width, seen.height) != (width, height) ? $"{seen.width} x {seen.height}, not {width} x {height}"
            : Empty(seen) ? "nothing on it" : null;
        using (var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.CreateNew))
            file.Write(seen.EncodeToPNG());
        Fault ??= fault;
    }

    // The window is hidden and has no frame: with one, Windows keeps it lower than a screen of 1080 lines.
    internal static bool Fits(int width, int height)
    {
        if (fitting++ == 0)
        {
            var engine = AccessTools.TypeByName("Waylith.EngineApplication");
            var kind = AccessTools.TypeByName("Waylith.Windowing.IWindow");
            object window = engine.GetProperty("Window").GetValue(engine.GetProperty("Instance").GetValue(null));
            kind.GetProperty("Decorated").SetValue(window, false);
            var size = kind.GetMethod("RequestSize");
            var pixels = AccessTools.Method(size.GetParameters()[0].ParameterType, "Physical", new[] { typeof(int), typeof(int) });
            size.Invoke(window, new[] { pixels.Invoke(null, new object[] { width, height }) });
        }
        return fitting > ((Screen.width, Screen.height) == (width, height) ? 10 : 120);
    }

    // A read that failed comes back in one colour.
    internal static bool Empty(Texture2D seen)
    {
        var pixels = seen.GetPixels32();
        var first = pixels[0];
        int other = 0, looked = 0;
        for (int i = 0; i < pixels.Length; i += 97, looked++)
            if (Math.Abs(pixels[i].r - first.r) + Math.Abs(pixels[i].g - first.g) + Math.Abs(pixels[i].b - first.b) > 12) other++;
        return other < looked / 50;
    }
}
