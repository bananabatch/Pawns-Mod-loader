// SPDX-License-Identifier: MPL-2.0
// Locks a mod for "Pawns test build" in the manager's settings:
//
//     dotnet run --project dev/LockTestBuild -- Mod.spacemod locked-file [older-locked-file]
//
// The password is read from the PAWNS_TEST_PASSWORD variable, or from the first line typed in, so it never ends up in a
// command or in this repository. Give the file that is online now as the third one: with the same password the new file
// then opens for everyone who unlocked that one, without asking them again.
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pawns.Manager.Services;

const int rounds = 600_000;
if (args.Length is < 2 or > 3) { Console.Error.WriteLine("LockTestBuild Mod.spacemod locked-file [older-locked-file]"); return 2; }
string? password = Environment.GetEnvironmentVariable("PAWNS_TEST_PASSWORD") ?? Console.ReadLine();
if (string.IsNullOrWhiteSpace(password)) { Console.Error.WriteLine("No password."); return 2; }
password = password.Trim();

byte[] build = File.ReadAllBytes(args[0]);
JsonObject mod;
using (var zip = new ZipArchive(new MemoryStream(build)))
using (var json = (zip.GetEntry("mod.json") ?? throw new InvalidDataException("There is no mod.json in it.")).Open())
    mod = JsonNode.Parse(json)!.AsObject();
var about = new JsonObject();
foreach (string name in new[] { "id", "name", "author", "version", "description" }) about[name] = mod[name]?.GetValue<string>() ?? "";

// The same salt as before gives the same key, so testers don't have to type the password again.
byte[]? header = null;
if (args.Length == 3)
{
    using var older = File.OpenRead(args[2]);
    header = LockedFile.ReadHeader(older);
    try { LockedFile.ReadAbout(older, header, LockedFile.KeyFrom(password, LockedFile.Salt(header), LockedFile.Rounds(header))); }
    catch (LockedFile.WrongPassword) { Console.WriteLine("The older file has another password, so everyone is asked for the new one."); header = null; }
}
if (header == null)
{
    header = new byte[LockedFile.HeaderSize];
    LockedFile.Magic.CopyTo(header);
    header[8] = LockedFile.Format;
    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(9), rounds);
    RandomNumberGenerator.Fill(header.AsSpan(13));
}

byte[] key = LockedFile.KeyFrom(password, LockedFile.Salt(header), LockedFile.Rounds(header));
byte[] first = Lock(JsonSerializer.SerializeToUtf8Bytes(about), header), tag = first[^LockedFile.TagSize..];
byte[] size = new byte[4];
BinaryPrimitives.WriteInt32LittleEndian(size, first.Length - LockedFile.NonceSize - LockedFile.TagSize);
byte[] second = Lock(build, LockedFile.Tie(header, tag));
File.WriteAllBytes(args[1], header.Concat(size).Concat(first).Concat(second).ToArray());

// Open it again the way the manager does.
using var check = File.OpenRead(args[1]);
byte[] start = LockedFile.ReadHeader(check), again = LockedFile.KeyFrom(password, LockedFile.Salt(start), LockedFile.Rounds(start));
var (text, found) = LockedFile.ReadAbout(check, start, again);
var rest = new MemoryStream();
check.CopyTo(rest);
if (!LockedFile.ReadBuild(rest.ToArray(), start, again, found).AsSpan().SequenceEqual(build)) throw new InvalidDataException("The locked file doesn't open to the same mod.");
Console.WriteLine($"Locked {mod["name"]} {mod["version"]}: {args[1]}, {check.Length:N0} bytes. It opens again with the password.");
return 0;

byte[] Lock(byte[] plain, byte[] tie)
{
    var part = new byte[LockedFile.NonceSize + plain.Length + LockedFile.TagSize];
    RandomNumberGenerator.Fill(part.AsSpan(0, LockedFile.NonceSize));
    using var aes = new AesGcm(key, LockedFile.TagSize);
    aes.Encrypt(part.AsSpan(0, LockedFile.NonceSize), plain, part.AsSpan(LockedFile.NonceSize, plain.Length), part.AsSpan(part.Length - LockedFile.TagSize), tie);
    return part;
}
