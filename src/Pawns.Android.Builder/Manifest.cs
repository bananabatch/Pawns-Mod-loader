// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Pawns.Android.Builder;

/// <summary>AndroidManifest.xml as it is inside an APK: a list of texts, then the XML in packed form.</summary>
sealed class Manifest
{
    // Android's own numbers for the attributes looked at here.
    const uint LabelId = 0x01010001, IconId = 0x01010002, NameId = 0x01010003, VersionNameId = 0x0101021c, ExtractLibrariesId = 0x010104ea, KeepDataId = 0x0101059a;
    const byte IsReference = 1, IsText = 3, IsYesNo = 0x12;

    readonly byte[] data;
    readonly StringPool pool;
    readonly List<Attribute> attributes = new();
    /// <summary>Where the application element starts, counted like <see cref="Attribute.At"/>.</summary>
    readonly int application = -1;

    /// <param name="At">Where the attribute is in the file, counted from the end of the list of texts, so new texts don't move it.</param>
    sealed record Attribute(string Element, string Name, uint Id, int At, byte Type, uint Value);

    public Manifest(byte[] data)
    {
        this.data = data;
        if (ReadUInt16LittleEndian(data) != 0x0003) throw new InvalidDataException("the app's manifest is not packed XML");
        pool = new StringPool(data.AsSpan(8));
        int texts = 8 + pool.Length;
        uint[] ids = [];
        for (int at = texts; at < data.Length;)
        {
            ReadOnlySpan<byte> chunk = data.AsSpan(at);
            int size = ReadInt32LittleEndian(chunk[4..]), header = ReadUInt16LittleEndian(chunk[2..]);
            if (size < 8) throw new InvalidDataException("the app's manifest is damaged");
            switch (ReadUInt16LittleEndian(chunk))
            {
                case 0x0180: // the numbers of the attributes whose names come first in the list of texts
                    ids = new uint[(size - header) / 4];
                    for (int i = 0; i < ids.Length; i++) ids[i] = ReadUInt32LittleEndian(chunk[(header + 4 * i)..]);
                    break;
                case 0x0102: // the start of an element
                    ReadOnlySpan<byte> element = chunk[header..];
                    string elementName = pool.Texts[ReadInt32LittleEndian(element[4..])];
                    if (elementName == "application" && application < 0) application = at - texts;
                    int first = ReadUInt16LittleEndian(element[8..]), step = ReadUInt16LittleEndian(element[10..]), count = ReadUInt16LittleEndian(element[12..]);
                    for (int i = 0; i < count; i++)
                    {
                        ReadOnlySpan<byte> a = element[(first + i * step)..];
                        int name = ReadInt32LittleEndian(a[4..]);
                        attributes.Add(new(elementName, pool.Texts[name], name < ids.Length ? ids[name] : 0, at - texts + header + first + i * step, a[15], ReadUInt32LittleEndian(a[16..])));
                    }
                    break;
            }
            at += size;
        }
    }

    Attribute? Find(string element, uint id) => attributes.FirstOrDefault(a => a.Element == element && a.Id == id);
    string? Text(Attribute? a) => a is { Type: IsText } ? pool.Texts[(int)a.Value] : null;

    public string Package => Text(attributes.FirstOrDefault(a => a is { Element: "manifest", Name: "package" })) ?? throw new InvalidDataException("the app's manifest has no package name");
    public string? Version => Text(Find("manifest", VersionNameId));
    /// <summary>The app's name, or null when it is only a number that points into the resources.</summary>
    public string? Label => Text(Find("application", LabelId));
    /// <summary>The number of the app's icon in the resources.</summary>
    public uint? Icon => Find("application", IconId) is { Type: IsReference } a ? a.Value : null;
    /// <summary>True when Android unpacks the app's libraries on installing, so they may be compressed. That is also what happens when the manifest doesn't say.</summary>
    public bool ExtractsLibraries => Find("application", ExtractLibrariesId) is not { Type: IsYesNo, Value: 0 };
    /// <summary>True when Android asks whether to keep the player's worlds when the app is removed.</summary>
    public bool AsksToKeepData => Find("application", KeepDataId) is { Type: IsYesNo, Value: not 0 };
    public IEnumerable<string> Texts => pool.Texts;
    /// <summary>The other apps this one says it wants to see. Android hides all others from it.</summary>
    public IEnumerable<string?> Sees => attributes.Where(a => a is { Element: "package", Id: NameId }).Select(Text);

    /// <summary>Another package name and another app name; the app can see one other app; and Android asks before it deletes the player's worlds.</summary>
    public byte[] Change(string package, string label, string sees)
    {
        string old = Package;
        // A part of the app whose program code is under the package name keeps that name in the code, so renaming it would break it.
        foreach (Attribute a in attributes.Where(a => a.Id == NameId && a.Element is "application" or "activity" or "service" or "receiver" or "provider"))
            if (Text(a) is { } name && (name.StartsWith('.') || name.StartsWith(old + ".", StringComparison.Ordinal)))
                throw new NotSupportedException($"the manifest names a part of the app after its package ({a.Element})");
        Attribute oldLabel = Find("application", LabelId) ?? throw new NotSupportedException("the manifest gives the app no name");
        Attribute keepData = Find("application", KeepDataId) is { Type: IsYesNo } k ? k : throw new NotSupportedException("the manifest doesn't say what happens to the player's data");

        Attribute aName = attributes.FirstOrDefault(a => a is { Id: NameId, Type: IsText } && a.At < application) ?? throw new NotSupportedException("the manifest names nothing before the app itself");

        for (int i = 0; i < pool.Texts.Count; i++)
            if (pool.Texts[i] == old || pool.Texts[i].StartsWith(old + ".", StringComparison.Ordinal)) pool.Texts[i] = package + pool.Texts[i][old.Length..];
        pool.Texts.Add(label); // at the end, because the numbers of all others must stay
        byte[] rest = data[(8 + pool.Length)..];
        // The way into the app on the home screen can have a name of its own. When it is the same one, it changes too.
        foreach (Attribute a in attributes.Where(a => a.Id == LabelId && (a.Type, a.Value) == (oldLabel.Type, oldLabel.Value)))
        {
            WriteInt32LittleEndian(rest.AsSpan(a.At + 8), pool.Texts.Count - 1);
            rest[a.At + 15] = IsText;
            WriteInt32LittleEndian(rest.AsSpan(a.At + 16), pool.Texts.Count - 1);
        }
        WriteUInt32LittleEndian(rest.AsSpan(keepData.At + 16), uint.MaxValue);
        byte[] queries = Queries(sees, rest.AsSpan(aName.At, 8).ToArray());
        rest = [.. rest[..application], .. queries, .. rest[application..]];

        byte[] texts = pool.Write();
        var changed = new byte[8 + texts.Length + rest.Length];
        data.AsSpan(0, 4).CopyTo(changed);
        WriteInt32LittleEndian(changed.AsSpan(4), changed.Length);
        texts.CopyTo(changed, 8);
        rest.CopyTo(changed, 8 + texts.Length);
        return changed;
    }

    /// <summary>&lt;queries&gt;&lt;package android:name="..."/&gt;&lt;/queries&gt; in packed form. Its new texts go to the end of the list.</summary>
    /// <param name="androidName">How the manifest writes android:name: the number of the address behind "android" and the one of "name".</param>
    byte[] Queries(string app, byte[] androidName)
    {
        int Add(string text) { pool.Texts.Add(text); return pool.Texts.Count - 1; }
        int queries = Add("queries"), package = Add("package"), name = Add(app);
        var packed = new MemoryStream();
        var to = new BinaryWriter(packed); // writes the low byte first, like Android
        Start(queries, 0);
        Start(package, 1);
        to.Write(androidName);
        to.Write(name);          // the text as it was typed
        to.Write((ushort)8);     // the size of what follows
        to.Write((byte)0);
        to.Write(IsText);
        to.Write(name);
        End(package);
        End(queries);
        return packed.ToArray();

        void Head(ushort kind, int size)
        {
            to.Write(kind);
            to.Write((ushort)16);
            to.Write(size);
            to.Write(0);         // no line number
            to.Write(-1);        // no comment
            to.Write(-1);        // no namespace
        }
        void Start(int element, ushort attributes)
        {
            Head(0x0102, 36 + 20 * attributes);
            to.Write(element);
            to.Write((ushort)20); // where the attributes start, and how big one is
            to.Write((ushort)20);
            to.Write(attributes);
            to.Write((ushort)0); // no id, class or style
            to.Write((ushort)0);
            to.Write((ushort)0);
        }
        void End(int element)
        {
            Head(0x0103, 24);
            to.Write(element);
        }
    }
}
