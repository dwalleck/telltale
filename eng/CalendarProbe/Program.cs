// Throwaway probe: compare the real calendar with an earliest-instant model, NOT NodaTime.
using System.Text.Json;
using Telltale.Core.Calendar;
using Telltale.Core.Intervals;
using Telltale.Core.Storage;
using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var results=new List<object>();
TimeZoneInfo.TransitionTime At(int month,int day,int hour)=>TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1,1,1,hour,0,0),month,day);
var delta=TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026,1,1),new DateTime(2026,12,31),TimeSpan.FromMinutes(10),At(3,2,0),At(9,1,1));
var custom=TimeZoneInfo.CreateCustomTimeZone("Synthetic +10m",TimeSpan.Zero,"Probe","Standard","Alternate",[delta]);
void Run(string title,string id,string date,string a,string b,bool holiday=false,bool weekends=false){
 var zone=id==custom.Id?custom:TimeZoneInfo.FindSystemTimeZoneById(id);
 var d=DateOnly.Parse(date);var cal=new BusinessCalendar(zone,holiday?[d]:[],weekends?[]:null);
 var span=new Interval(DateTimeOffset.Parse(a),DateTimeOffset.Parse(b));
 DateOnly Local(DateTimeOffset x)=>DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(x,zone).DateTime);
 // Selected fixtures have minute-aligned transitions. Scan instants, not wall-clock offsets.
 DateTimeOffset? Earliest(DateOnly day){var t=new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero).AddHours(-15);for(int m=0;m<60*54;m++,t=t.AddMinutes(1))if(Local(t)==day)return t;return null;}
 var start=Earliest(d);var end=Earliest(d.AddDays(1));var today=cal.DayInterval(d);
 double? model=null;
 if(start is {} s && end is {} e){var day=new Interval(s,e);model=cal.IsBusinessDay(d)&&span.Intersect(day) is {} overlap?overlap.Duration/day.Duration:0;}
 var actual=cal.Measure(span);
 results.Add(new {title,id,date,holiday,weekends,from=StoredTime.ToStored(span.Start),until=StoredTime.ToStored(span.End),actualStart=StoredTime.ToStored(today.Start),modelStart=StoredTime.ToStored(start),actualHours=today.Duration.TotalHours,modelHours=(end-start)?.TotalHours,days=actual.Days,model,elapsed=actual.Time.TotalHours,first=Local(span.Start).ToString("O"),last=Local(span.End).ToString("O")});
}
Run("Ordinary day","America/Chicago","2026-03-02","2026-03-02T06:00Z","2026-03-03T06:00Z");
Run("Holiday","America/Chicago","2026-03-02","2026-03-02T06:00Z","2026-03-03T06:00Z",true);
Run("Ends at midnight","America/Chicago","2026-03-02","2026-03-02T22:00Z","2026-03-03T06:00Z");
Run("Last millisecond","America/Chicago","2026-03-02","2026-03-03T05:59:59.999Z","2026-03-03T06:00Z");
Run("Spring forward","America/Chicago","2026-03-08","2026-03-08T06:00Z","2026-03-09T05:00Z",weekends:true);
Run("Fall back","America/Chicago","2026-11-01","2026-11-01T05:00Z","2026-11-02T06:00Z",weekends:true);
Run("Missing midnight","America/Sao_Paulo","2018-11-04","2018-11-04T03:00Z","2018-11-05T02:00Z",weekends:true);
Run("Repeated midnight","America/Havana","2024-11-03","2024-11-03T04:00Z","2024-11-03T05:00Z",weekends:true);
Run("Ten-minute gap",custom.Id,"2026-03-02","2026-03-02T00:00Z","2026-03-02T00:05Z");
Run("Before skipped date","Pacific/Apia","2011-12-29","2011-12-29T10:00Z","2011-12-30T10:00Z");
Run("Skipped date","Pacific/Apia","2011-12-30","2011-12-30T10:00Z","2011-12-30T10:00Z");
Run("Windows ID","Central Standard Time","2026-03-02","2026-03-02T06:00Z","2026-03-03T06:00Z");
Console.WriteLine(JsonSerializer.Serialize(results));
