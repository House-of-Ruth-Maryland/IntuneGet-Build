using System.Text.Json;
using Snooze;

internal static class SelfTests
{
    public static int Run(string? output)
    {
        var results=new List<string>();string root=Path.Combine(Path.GetTempPath(),"snooze-tests-"+Guid.NewGuid());
        long now=DateTimeOffset.Parse("2026-11-28T17:00:00Z").ToUnixTimeMilliseconds();
        Policy P(int count=3,int days=3,bool daysOnly=false,long? cutoff=null)=>new(){CampaignId="11111111-1111-4111-8111-111111111111",DeploymentId="22222222-2222-4222-8222-222222222222",Audience="test-machine",DisplayName="Synthetic test",Count=count,Days=days,DaysOnly=daysOnly,Cutoff=cutoff,ValidUntil=now+30L*86400000,Digest=new string('a',64)};
        void Assert(bool ok,string name){if(!ok)throw new Exception(name);results.Add(name);}
        void Throws(Action action,string name){try{action();}catch{results.Add(name);return;}throw new Exception(name);}
        Ledger S(Policy p)=>new(){CampaignId=p.CampaignId,DeploymentId=p.DeploymentId,PolicyDigest=p.Digest,PolicyRevision=p.Revision,Activated=now,LastUtc=now};
        Request Choice(Policy p,Ledger s,string action,string? id=null)=>new("Choose",p.CampaignId,p.Digest,s.Revision,s.Challenge,id??Guid.NewGuid().ToString("D"),action);
        try
        {
            var p=P();p.Validate();var s=S(p);var hour=Choice(p,s,"Hour");Decisions.Choose(p,s,hour,now,TimeZoneInfo.Utc);
            Assert(s.Choices==1&&s.NextPrompt==now+3600000&&!s.Ready,"hour commit");
            for(int i=1;i<5;i++){Decisions.Reconcile(p,s,now+i*300000);Assert(s.Choices==1&&s.NextPrompt==now+3600000&&!s.Ready,"waiting retry "+i);}
            Decisions.Choose(p,s,hour,now+1000,TimeZoneInfo.Utc);Assert(s.Choices==1,"idempotent acknowledgement retry");
            Throws(()=>Decisions.Choose(p,s,hour with{Action="Tomorrow"},now,TimeZoneInfo.Utc),"request-id action substitution refused");
            Throws(()=>Decisions.Choose(p,s,Choice(p,s,"Hour"),now,TimeZoneInfo.Utc),"no second choice while waiting");
            var last=P(1);var ls=S(last);Decisions.Choose(last,ls,Choice(last,ls,"Hour"),now,TimeZoneInfo.Utc);Decisions.Reconcile(last,ls,now+3599999);
            Assert(!ls.Ready&&ls.Choices==1,"final promised wait retained");Decisions.Reconcile(last,ls,now+3600000);Assert(ls.Ready,"final wait expiry ready");
            Throws(()=>Decisions.Choose(last,ls,Choice(last,ls,"Hour"),now+3600000,TimeZoneInfo.Utc),"ready latch is irrevocable");
            var zero=P(0);var zs=S(zero);Decisions.Reconcile(zero,zs,now);Assert(zs.Ready,"zero count ready without prompt");
            var day=P(days:1);var ds=S(day);ds.NextPrompt=now+3L*86400000;Decisions.Reconcile(day,ds,now+86400000);Assert(ds.Ready,"day bound wins");
            var both=P(days:3,cutoff:now+86400000);Assert(Decisions.Deadline(both,S(both))==now+86400000,"earlier absolute limit");
            var daysOnly=P(0,1,true);var dos=S(daysOnly);Decisions.Reconcile(daysOnly,dos,now);Assert(!dos.Ready&&Decisions.Get(daysOnly,dos,now,TimeZoneInfo.Utc).Hour!=null,"days-only ignores count");
            var exact=P(cutoff:now+3600000);Assert(Decisions.Get(exact,S(exact),now,TimeZoneInfo.Utc).Hour!=null,"exact hour boundary offered");
            var shortP=P(cutoff:now+3599999);Assert(Decisions.Get(shortP,S(shortP),now,TimeZoneInfo.Utc).Hour==null,"hour beyond cutoff hidden");
            var ins=S(p);Decisions.Choose(p,ins,Choice(p,ins,"InstallNow"),now,TimeZoneInfo.Utc);Assert(ins.Ready&&ins.Choices==0,"install now does not consume choice");
            var dis=S(p);Decisions.Choose(p,dis,Choice(p,dis,"Dismiss"),now,TimeZoneInfo.Utc);Assert(dis.Choices==0&&!dis.Ready&&dis.Backoff==now+3600000,"dismiss backoff without count");
            var stale=S(p);Throws(()=>Decisions.Choose(p,stale,Choice(p,stale,"Hour")with{Revision=99},now,TimeZoneInfo.Utc),"stale revision refused");
            var backwards=S(p);backwards.LastUtc=now+10000;Decisions.Reconcile(p,backwards,now-86400000);Assert(backwards.LastUtc==now+10000,"backward clock cannot rewind observed time");
            var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            foreach(string time in new[]{"2026-03-07T17:00:00Z","2026-10-31T16:00:00Z"})
            {long n=DateTimeOffset.Parse(time).ToUnixTimeMilliseconds();var t=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(Decisions.Tomorrow(n,zone)),zone);Assert(t.Hour==9&&t.Date==TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(n),zone).Date.AddDays(1),"DST local nine "+time);}
            var store=new StateStore(root);var saved=store.Load(p,now);Decisions.Choose(p,saved,Choice(p,saved,"Tomorrow"),now,zone);store.Save(saved);
            var reloaded=new StateStore(root).Load(p,now+1);Assert(reloaded.Choices==1&&reloaded.NextPrompt==saved.NextPrompt,"durable independent store restart");
            Throws(()=>store.Load(p with{Digest=new string('b',64)},now),"policy substitution cannot reset budget");
            File.WriteAllText(Path.Combine(root,p.CampaignId+".json"),"{broken");Throws(()=>store.Load(p,now),"corrupt history fails closed");
            File.Delete(Path.Combine(root,p.CampaignId+".json"));Throws(()=>store.Load(p,now),"missing registered history cannot reset budget");
            var report=new{Passed=results.Count,Tests=results,At=DateTimeOffset.UtcNow};string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
            if(output!=null)File.WriteAllText(output,json);Console.WriteLine(json);return 0;
        }
        catch(Exception e){var json=JsonSerializer.Serialize(new{Passed=results.Count,Error=e.Message});if(output!=null)File.WriteAllText(output,json);Console.Error.WriteLine(json);return 1;}
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
