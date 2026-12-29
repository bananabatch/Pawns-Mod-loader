// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.Database;
using Android.OS;

namespace PhonePatcher;

/// <summary>
/// The mods the player picked here for the modded game (by id, or by number for one from the hangar), and the ones the game says it has. Android keeps the two apps apart, so
/// the game fetches and tells this over <see cref="PickProvider"/>. The other side of it, with the format, is PhoneHandover in the loader.
/// </summary>
static class Picks
{
    static readonly object Lock = new(); // the game asks on another thread
    static string Folder => Directory.CreateDirectory(Path.Combine(Application.Context.FilesDir!.AbsolutePath, "picks")).FullName;
    public static string WantedFile => Path.Combine(Folder, "wanted");
    public static string HaveFile => Path.Combine(Folder, "have");

    public static List<string> Wanted
    {
        get { lock (Lock) { Settle(); return ReadWanted(); } }
    }

    /// <summary>Id and version of the mods in the modded game, as of the last time it was on its main menu.</summary>
    public static Dictionary<string, string> InGame
    {
        get
        {
            lock (Lock)
            {
                var mods = new Dictionary<string, string>(StringComparer.Ordinal);
                if (Maker.Installed == null) return mods; // the game was removed, and its mods with it
                foreach (var (id, version) in Read(HaveFile)["mods"] as JsonObject ?? new())
                    if (version is JsonValue v && v.TryGetValue(out string? text)) mods[id] = text;
                return mods;
            }
        }
    }

    public static void Set(string id, bool wanted)
    {
        lock (Lock)
        {
            Settle();
            List<string> now = ReadWanted();
            now.Remove(id);
            if (wanted) now.Add(id);
            Write(WantedFile, new JsonObject { ["mods"] = List(now) });
        }
    }

    /// <summary>Takes off what the game has dealt with. It only writes its own file, so that happens the next time one of the two is needed.</summary>
    public static void Settle()
    {
        lock (Lock)
        {
            JsonObject have = Read(HaveFile);
            List<string> done = Strings(have["done"]);
            if (done.Count == 0) return;
            Write(WantedFile, new JsonObject { ["mods"] = List(ReadWanted().Except(done)) });
            have["done"] = new JsonArray();
            Write(HaveFile, have);
        }
    }

    static List<string> ReadWanted() => Strings(Read(WantedFile)["mods"]);
    static List<string> Strings(JsonNode? list) => (list as JsonArray ?? new()).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s : "").Where(s => s.Length > 0).ToList();
    static JsonArray List(IEnumerable<string> texts) => new(texts.Select(t => (JsonNode)t).ToArray());

    /// <summary>What is in one of the files. Nothing, if it isn't there or the game is just writing it.</summary>
    static JsonObject Read(string file)
    {
        try { return File.Exists(file) && new FileInfo(file).Length < 1_000_000 ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new() : new(); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return new(); }
    }

    static void Write(string file, JsonObject what)
    {
        File.WriteAllText(file + ".part", what.ToJsonString());
        File.Move(file + ".part", file, overwrite: true);
    }
}

/// <summary>The two small files the modded game may open: it reads "wanted" and writes "have". No other app gets in, and nothing else can be reached.</summary>
[ContentProvider(new[] { Authority }, Exported = true)]
sealed class PickProvider : ContentProvider
{
    public const string Authority = "io.github.bananabatch.pawnsmodloader.mods";

    public override bool OnCreate() => true;

    public override ParcelFileDescriptor? OpenFile(Android.Net.Uri uri, string mode)
    {
        bool write = mode.StartsWith('w');
        if (CallingPackage == Maker.GamePackage)
        {
            if (uri.Path == "/wanted" && mode == "r")
            {
                Picks.Settle();
                if (!File.Exists(Picks.WantedFile)) File.WriteAllText(Picks.WantedFile, "{}");
                return ParcelFileDescriptor.Open(new Java.IO.File(Picks.WantedFile), ParcelFileMode.ReadOnly);
            }
            if (uri.Path == "/have" && write)
            {
                Picks.Settle(); // what it said before, in case nobody has looked since
                return ParcelFileDescriptor.Open(new Java.IO.File(Picks.HaveFile), ParcelFileMode.WriteOnly | ParcelFileMode.Create | ParcelFileMode.Truncate);
            }
        }
        throw new Java.IO.FileNotFoundException("not for you");
    }

    public override string? GetType(Android.Net.Uri uri) => null;
    public override ICursor? Query(Android.Net.Uri uri, string[]? columns, string? which, string[]? with, string? order) => null;
    public override Android.Net.Uri? Insert(Android.Net.Uri uri, ContentValues? values) => null;
    public override int Update(Android.Net.Uri uri, ContentValues? values, string? which, string[]? with) => 0;
    public override int Delete(Android.Net.Uri uri, string? which, string[]? with) => 0;
}
