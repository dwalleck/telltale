# macOS: wait4 reports process peak RSS in bytes. Usage: python3 compare.py /absolute/path/WriteProbe.dll
import hashlib,json,os,sqlite3,subprocess,sys,tempfile
from pathlib import Path
variants=['prepared','named','selective']
reference={}
for rep in range(-1,0 if '--verify-only' in sys.argv else 6):
 for mode in variants[rep%3:]+variants[:rep%3]:
  with tempfile.TemporaryDirectory() as d:
   for work in ('backfill','sync','derive'):
    check=rep<0
    with tempfile.TemporaryFile() as output:
     p=subprocess.Popen(['dotnet',sys.argv[1],mode,work,d]+(['check'] if check else []),stdout=output)
     _,status,usage=os.wait4(p.pid,0);p.returncode=os.waitstatus_to_exitcode(status)
     if p.returncode: raise RuntimeError((mode,work,p.returncode))
     output.seek(0);data=json.load(output)
    data.update(peak=usage.ru_maxrss,rep=rep)
    if check:
     db=sqlite3.connect(Path(d)/'probe.db')
     first=lambda q:db.execute(q).fetchone()[0]
     assert first('select count(*) from issue')==10000 and first('select count(*) from change')==100000
     assert first("select created from issue where issue_id='1'")=='2026-01-05T00:00:00.123Z'
     assert first("select story_points from issue where issue_id='3'") is None
     assert first("select story_points from issue where issue_id='1'")== (3 if work=='backfill' else 5)
     if work in ('sync','derive'):assert data['cancel']=='cancelled'
     if work=='derive':
      assert first('select count(*) from first_commit_issue where links_not_held=1 and first_commit is null and links_kept=0')==10000
      assert first('select count(*) from status_interval')==110000
     h=hashlib.sha256()
     for t, in db.execute("select name from sqlite_master where type='table' order by name"):
      for row in db.execute('select * from "'+t+'"'):
       h.update(repr((t,row)).encode())
     db.close();key=(data['digest'],data['result'],h.hexdigest())
     assert reference.setdefault(work,key)==key,(mode,work)
    data.pop('result');print(json.dumps(data),flush=True)
