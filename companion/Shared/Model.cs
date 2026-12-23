using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Snooze;

public sealed record Policy
{
    public int Schema { get; init; } = 1;
    public required string CampaignId { get; init; }
    public required string DeploymentId { get; init; }
    public required string Audience { get; init; }
    public required string DisplayName { get; init; }
    public int Revision { get; init; } = 1;
    public int Count { get; init; } = 3;
    public int Days { get; init; } = 3;
    public bool DaysOnly { get; init; }
    public long? Cutoff { get; init; }
    public long ValidUntil { get; init; }
    public string Digest { get; set; } = "";
    public void Validate()
    {
        if (Schema != 1 || !Guid.TryParseExact(CampaignId,"D",out _) || !Guid.TryParseExact(DeploymentId,"D",out _) || Revision < 1 ||
            string.IsNullOrWhiteSpace(Audience) || DisplayName.Length is < 1 or > 100 || Count is < 0 or > 1000 || Days is < 0 or > 365 ||
            (DaysOnly && Days == 0) || ValidUntil <= 0 || Cutoff is <= 0) throw new InvalidDataException("Invalid signed policy");
    }
}

public sealed record Ledger
{
    public int Schema { get; init; } = 1;
    public required string CampaignId { get; init; }
    public required string DeploymentId { get; init; }
    public required string PolicyDigest { get; init; }
    public int PolicyRevision { get; init; }
    public long Activated { get; init; }
    public long LastUtc { get; set; }
    public int Choices { get; set; }
    public long? NextPrompt { get; set; }
    public long Backoff { get; set; }
    public bool Ready { get; set; }
    public long Revision { get; set; } = 1;
    public string Challenge { get; set; } = Guid.NewGuid().ToString("D");
    public string LastRequest { get; set; } = "";
    public string LastAction { get; set; } = "";
    public string ChosenZone { get; set; } = "";
}

public sealed record View
{
    public bool Ok { get; init; } = true;
    public string Error { get; init; } = "";
    public string State { get; init; } = "Blocked";
    public string DisplayName { get; init; } = "";
    public string CampaignId { get; init; } = "";
    public string Digest { get; init; } = "";
    public long Revision { get; init; }
    public string Challenge { get; init; } = "";
    public int Choices { get; init; }
    public int Remaining { get; init; }
    public long? NextPrompt { get; init; }
    public long? Hour { get; init; }
    public long? Tomorrow { get; init; }
    public long? Deadline { get; init; }
    public bool Eligible { get; init; }
}

public sealed record Request(string Operation, string CampaignId, string Digest = "", long Revision = 0,
    string Challenge = "", string RequestId = "", string Action = "");

public static class Decisions
{
    public static long? Deadline(Policy p, Ledger s)
    {
        long? relative = p.Days == 0 ? null : checked(s.Activated + (long)p.Days * 86400000);
        return relative is null ? p.Cutoff : p.Cutoff is null ? relative : Math.Min(relative.Value,p.Cutoff.Value);
    }
    public static long Tomorrow(long now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(now),zone).Date.AddDays(1).AddHours(9);
        if (zone.IsInvalidTime(local)) throw new InvalidDataException("Tomorrow at nine is not a valid local instant");
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local,offset).ToUnixTimeMilliseconds();
    }
    public static bool Reconcile(Policy p, Ledger s, long now)
    {
        // A backward clock cannot create a new allowance. Admin/SYSTEM clock tampering is outside the boundary.
        now = Math.Max(now,s.LastUtc);
        bool changed = false;
        if (now > s.LastUtc) {s.LastUtc=now; changed=true;}
        var deadline=Deadline(p,s);
        if (!s.Ready && (deadline is not null && now >= deadline ||
            ((!p.DaysOnly && s.Choices >= p.Count) && (s.NextPrompt is null || now >= s.NextPrompt))))
        { s.Ready=true; s.Revision++; s.Challenge=""; changed=true; }
        return changed;
    }
    public static View Get(Policy p, Ledger s, long now, TimeZoneInfo zone)
    {
        now=Math.Max(now,s.LastUtc);
        long? deadline=Deadline(p,s), hour=null, tomorrow=null;
        bool waiting=!s.Ready && ((s.NextPrompt is not null && now<s.NextPrompt) || now<s.Backoff);
        if (!s.Ready && !waiting && (p.DaysOnly || s.Choices<p.Count))
        {
            long h=checked(now+3600000), t=Tomorrow(now,zone);
            if (deadline is null || h<=deadline) hour=h;
            if (deadline is null || t<=deadline) tomorrow=t;
        }
        return new View {State=s.Ready?"Ready":waiting?"Snoozed":"AwaitingChoice",DisplayName=p.DisplayName,
            CampaignId=p.CampaignId,Digest=p.Digest,Revision=s.Revision,Challenge=s.Challenge,Choices=s.Choices,
            Remaining=p.DaysOnly?-1:Math.Max(0,p.Count-s.Choices),NextPrompt=s.NextPrompt,Hour=hour,Tomorrow=tomorrow,Deadline=deadline,Eligible=s.Ready};
    }
    public static void Choose(Policy p, Ledger s, Request r, long now, TimeZoneInfo zone)
    {
        if (!Guid.TryParseExact(r.RequestId,"D",out _)) throw new InvalidDataException("Invalid request identity");
        if (r.RequestId==s.LastRequest)
        { if (r.Action!=s.LastAction) throw new InvalidDataException("Request identity reused for another action"); return; }
        var view=Get(p,s,now,zone);
        if (view.State!="AwaitingChoice" || r.Revision!=s.Revision || r.Challenge!=s.Challenge)
            throw new InvalidDataException("Choice is no longer available");
        long? next=r.Action switch {"Hour"=>view.Hour,"Tomorrow"=>view.Tomorrow,_=>null};
        if (r.Action=="InstallNow") s.Ready=true;
        else if (r.Action=="Dismiss") s.Backoff=Math.Min(checked(now+3600000),view.Deadline??long.MaxValue);
        else if (next is not null)
        {s.Choices=checked(s.Choices+1);s.NextPrompt=next;s.Backoff=0;s.ChosenZone=zone.Id;}
        else throw new InvalidDataException("Choice is outside the policy limit");
        s.LastRequest=r.RequestId;s.LastAction=r.Action;s.Revision++;s.Challenge=Guid.NewGuid().ToString("D");
    }
}

public sealed class StateStore
{
    private readonly string root;
    public StateStore(string root) {this.root=root;Directory.CreateDirectory(root);}
    private string PathFor(string id)=>Path.Combine(root,Guid.ParseExact(id,"D").ToString("D")+".json");
    public Ledger Load(Policy p,long now)
    {
        string path=PathFor(p.CampaignId), marker=path+".registered";
        if (!File.Exists(path))
        {
            if (File.Exists(marker)) throw new InvalidDataException("Previously registered history is missing");
            var created=new Ledger {CampaignId=p.CampaignId,DeploymentId=p.DeploymentId,PolicyDigest=p.Digest,PolicyRevision=p.Revision,Activated=now,LastUtc=now};
            Save(created);Atomic(marker,"registered");return created;
        }
        var state=JsonSerializer.Deserialize<Ledger>(File.ReadAllText(path))??throw new InvalidDataException("Unreadable history");
        if (state.Schema!=1 || state.CampaignId!=p.CampaignId || state.DeploymentId!=p.DeploymentId || state.PolicyDigest!=p.Digest ||
            state.PolicyRevision!=p.Revision || state.Activated<=0 || state.LastUtc<state.Activated || state.Choices<0 || state.Revision<1 ||
            (!state.Ready && !Guid.TryParseExact(state.Challenge,"D",out _))) throw new InvalidDataException("History does not match signed policy");
        if (!File.Exists(marker)) Atomic(marker,"registered");
        return state;
    }
    public void Save(Ledger state)=>Atomic(PathFor(state.CampaignId),JsonSerializer.Serialize(state));
    private static void Atomic(string path,string text)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
            {var bytes=System.Text.Encoding.UTF8.GetBytes(text);f.Write(bytes);f.Flush(true);}
            if (File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
        }
        finally {if(File.Exists(temp))File.Delete(temp);}
    }
}
