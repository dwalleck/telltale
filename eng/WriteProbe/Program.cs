// Throwaway synthetic probe. One process per variant and workload. Run via compare.py.
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using Telltale.Core.Storage;
using Telltale.Core.Workflow;
using Telltale.Core.Derive;
using Telltale.Core.Configuration;
using Telltale.Storage.Sqlite;
using Telltale.Reporting;
using Microsoft.Data.Sqlite;

var (mode,work,dir)=(args[0],args[1],args[2]);
BenchStore.Mode=mode;
var db=Path.Combine(dir,"probe.db");
var store=new BenchStore(db);
await store.InitializeAsync();
var day=new DateTimeOffset(2026,1,5,1,0,0,123,TimeSpan.FromHours(1));
var evidence=new FirstCommitEvidenceSettings(new HashSet<string>());
var settings=new DerivationSettings(new(new(new Dictionary<string,StatusRole>{{"1",new NotStartedRole()},{"2",new WorkRole()},{"3",new WorkRole()},{"4",new DoneRole()}}),new HashSet<string>()),new(TimeZoneInfo.Utc)){FirstCommitEvidence=evidence,DevelopmentLinkScope="probe"};
RawBatch Batch(int n,bool replace){
 var issues=Enumerable.Range(1,n).Select(i=>new RawIssue{IssueId=$"{i}",IssueTypeId="1",Created=day,Updated=day.AddDays(replace?6:7),StatusId="4",ResolutionId=i%2==0?null:"1",StoryPoints=i%3==0?null:replace?3:5,AssigneeHash=null,SprintIds="1",IssueKey=$"FAKE-{i}"}).ToArray();
 var path=new[]{"1","2","3","2","3","2","3","2","3","2","4"};
 var changes=issues.SelectMany(i=>Enumerable.Range(0,10).Select(j=>new RawChange(i.IssueId+"0"+j,i.IssueId,day.AddHours(10*(j+1)),ChangeFields.Status,path[j],path[j+1]))).ToArray();
 var rows=new RawData(issues,changes,[new("1",1,"Synthetic",SprintStates.Closed,day,day.AddDays(10),day.AddDays(10))],Enumerable.Range(1,4).Select(i=>new RawStatus($"{i}",$"Stage {i}","synthetic")).ToArray());
 return new(rows,new("jira",new("https://example.invalid",1,"FAKE",null,"status"),day.AddDays(replace?6:7)),"synthetic"){ReplacesEverything=replace};
}
var batch=work=="derive"?null:Batch(work=="backfill"?10000:100,work=="backfill");
var source=new DerivedSource(await store.ReadRawDigestAsync()??"","UTC","[]","[]","{}","[]","{}", FirstCommitEvidence:DerivedSource.FirstCommitEvidenceOf(evidence));
var marks=new List<(string Name,long Clock,long Alloc)>(64);
void Mark(string name)=>marks.Add((name,Stopwatch.GetTimestamp(),GC.GetTotalAllocatedBytes(true)));
BenchStore.Mark=Mark;
GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
Mark("start");
if(work=="derive"){
 Mark("read");var raw=await store.ReadRawAsync();Mark("compute");
 var derived=Derivation.Derive(raw,settings,day.AddDays(12));Mark("other");
 await store.ReplaceDerivedAsync(derived,source);
}else await store.WriteRawAsync(batch!);
Mark("end");
// Parent uses wait4 for peak RSS; no validation inside measured runs.
var stats=marks.Zip(marks.Skip(1),(a,b)=>new {a.Name,ms=Stopwatch.GetElapsedTime(a.Clock,b.Clock).TotalMilliseconds,alloc=b.Alloc-a.Alloc}).ToArray();
BenchStore.Mark=_=>{};
var digest=await store.ReadRawDigestAsync();
var result=new List<string>();
if(args.Length>3 && work=="derive"){
 foreach(var view in new[]{"time_in_status_per_sprint","cycle_time_per_sprint_and_bucket","first_commit_evidence_per_sprint","first_commit_source_per_sprint","delivered_per_sprint"}){
 var rows=await store.QueryViewRowsAsync($"SELECT * FROM {view} ORDER BY 1,2;");result.Add(JsonSerializer.Serialize(rows));}
 var pair=await SprintReport.WriteAsync(store,"1",TimeZoneInfo.Utc,[],source,dir);
 foreach(var file in new[]{pair.Report,pair.Summary})result.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
}
string? cancel=null;
if(args.Length>3 && work=="sync"){
 using var cts=new CancellationTokenSource();int n=0;BenchStore.Tick=()=>{if(++n==500)cts.Cancel();};
 try{await store.WriteRawAsync(Batch(100,true),cts.Token);cancel="ignored";}catch(OperationCanceledException){cancel="cancelled";}
 BenchStore.Tick=()=>{};
}
if(args.Length>3 && work=="derive"){
 // Storage-only stress fixture: alternate present and absent values; never use invented rows as metrics.
 var original=Derivation.Derive(await store.ReadRawAsync(),settings,day.AddDays(12));
 var wide=original with { FirstCommitIssues=original.FirstCommitIssues.Select((x,i)=>i%2==0 ? x with {
  FirstCommit=day.AddHours(-1),Reason=null,CommitPredatesCreation=true,OffsetDays=-11.0/24,
  AttributedPullRequests=1,OpenedByDelivery=1,LinksNotHeld=false,LinksKept=true
 }: x with {Reason=FirstCommitReasons.MissingHistory,WorkObservedBy=day.AddHours(2)}).ToArray() };
 using var cts=new CancellationTokenSource();int n=0;BenchStore.Tick=()=>{if(++n==5000)cts.Cancel();};
 try{await store.ReplaceDerivedAsync(wide,source,cts.Token);cancel="ignored";}catch(OperationCanceledException){cancel="cancelled";}
 BenchStore.Tick=()=>{};
 await using var conn=new SqliteConnection($"Data Source={db};Pooling=False");await conn.OpenAsync();
 async Task<long> Count(string filter){await using var q=conn.CreateCommand();q.CommandText="SELECT count(*) FROM first_commit_issue WHERE "+filter;return (long)(await q.ExecuteScalarAsync())!;}
 if(await Count("first_commit IS NULL AND links_kept=0")!=10000)throw new Exception("derive rollback");
 await store.ReplaceDerivedAsync(wide,source);
 if(await Count("first_commit='2026-01-04T23:00:00.123Z' AND reason IS NULL AND links_kept=1 AND commit_predates_creation=1")!=5000 || await Count("first_commit IS NULL AND work_observed_by='2026-01-05T02:00:00.123Z'")!=5000)throw new Exception("wide row");
 await store.ReplaceDerivedAsync(original,source);
}
SqliteConnection.ClearAllPools();
Console.WriteLine(JsonSerializer.Serialize(new{mode,work,stats,digest,result,cancel,version=Environment.Version.ToString(),sqlite=SQLitePCL.raw.sqlite3_libversion().utf8_to_string()}));
