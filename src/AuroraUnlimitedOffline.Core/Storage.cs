using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aurora.Features;

internal static class Storage
{
    private sealed record Preferences(int Version, Limit Mode);
    private static readonly JsonSerializerOptions Options = new()
        { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false };

    internal static T? Read<T>(string path) where T : class
    {
        try
        {
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (stream.Length is <= 0 or > 16384) throw new InvalidDataException("Unexpected file length.");
            return JsonSerializer.Deserialize<T>(stream,Options) ?? throw new InvalidDataException("Missing object.");
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException e) { throw new InvalidDataException("Malformed data.",e); }
    }

    internal static void Write<T>(string path, T value)
    {
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(stream,value,Options);
                stream.Flush(true);
            }
            File.Move(temp,path,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static Limit ReadLimit(string path)
    {
        var item = Read<Preferences>(path);
        if (item == null) return Limit.Unlimited;
        if (item.Version!=1 || !Enum.IsDefined(item.Mode)) throw new InvalidDataException("Unknown preference.");
        return item.Mode;
    }

    internal static void SetLimit(string path, Limit value)
    {
        if (!Enum.IsDefined(value)) throw new InvalidDataException("Invalid limit.");
        _ = ReadLimit(path);
        Write(path,new Preferences(1,value));
    }
}

/// <summary>Two-phase receipt. No item data, character names or save contents are stored here.</summary>
internal sealed class Journal : IDisposable
{
    private sealed record Cursor(int Version,Guid Slot,long Stamp,double Due,double Next,string? Body,string? Confirmed);
    private sealed record Envelope(Cursor Record,string Check);
    private readonly FileStream lease;
    private readonly Guid slot;
    internal string Path { get; }
    private bool closed;

    internal Journal(string dir,Guid id)
    {
        if (id==Guid.Empty) throw new InvalidDataException("Missing character.");
        Path = System.IO.Path.Combine(dir,id.ToString("N")+".json");
        slot = id;
        lease = new FileStream(Path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    private static string Digest(Cursor record) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(record)));
    private static bool ValidBody(string? body) =>
        body is { Length:64 } && Array.TrueForAll(body.ToCharArray(),Uri.IsHexDigit);

    private static void Validate(Cursor record, Guid id)
    {
        if (record.Version!=1 || record.Slot!=id || record.Stamp<=DateTime.UnixEpoch.Ticks ||
            record.Stamp>DateTime.MaxValue.Ticks || !Plan.Valid(record.Due) || !Plan.Valid(record.Next) ||
            (record.Body==null ? record.Next!=0 : !ValidBody(record.Body)) ||
            (record.Due==0 ? record.Confirmed!=null : !ValidBody(record.Confirmed)))
            throw new InvalidDataException("Invalid receipt.");
    }

    private Cursor? Read()
    {
        ObjectDisposedException.ThrowIf(closed,this);
        var env = Storage.Read<Envelope>(Path);
        if (env==null) return null;
        if (env.Record==null || Digest(env.Record)!=env.Check) throw new InvalidDataException("Receipt mismatch.");
        Validate(env.Record,slot);
        return env.Record;
    }

    private void Put(Cursor value)
    {
        Validate(value,slot);
        Storage.Write(Path,new Envelope(value,Digest(value)));
    }

    internal double Resume(long stamp,Func<string> persistedBody)
    {
        var old = Read();
        if (old==null) return 0;
        if (stamp<old.Stamp) throw new InvalidDataException("Older save.");
        if (stamp==old.Stamp)
        {
            if (old.Due!=0 && old.Confirmed!=persistedBody())
                throw new InvalidDataException("Stored save no longer matches this checkpoint.");
            return old.Due;
        }
        if (old.Body==null)
        {
            if (old.Due!=0) throw new InvalidDataException("Unrelated save.");
            return 0;
        }
        // Crash between the game writing its local save and committing this
        // receipt. A newer timestamp alone is not proof of the completed slice.
        if (old.Body!=persistedBody()) throw new InvalidDataException("Unconfirmed save.");
        // Repair the interrupted acknowledgement even for the final slice:
        // the next ordinary autosave may already contain unrelated progress.
        Commit(stamp,old.Next);
        return old.Next;
    }

    internal void Prepare(long stamp,double before,double after,string proof)
    {
        var old=Read();
        if (old==null ? before!=0 :
            stamp<old.Stamp || old.Due!=before || (stamp>old.Stamp && (before!=0 || old.Body!=null)))
            throw new InvalidDataException("Stale receipt.");
        Put(new Cursor(1,slot,stamp,before,after,proof,old?.Confirmed));
    }

    internal void Commit(long stamp,double after)
    {
        var old=Read();
        if (old?.Body==null || stamp<=old.Stamp || after!=old.Next)
            throw new InvalidDataException("Unexpected commit.");
        Put(new Cursor(1,slot,stamp,after,0,null,after==0 ? null : old.Body));
    }

    public void Dispose()
    {
        closed=true;
        lease.Dispose();
    }
}
