# Throwaway: run in an isolated worktree. Generate a sibling store, never edit the production source.
from pathlib import Path
import re
folder=Path(__file__).resolve().parents[2]/'src/Telltale.Storage.Sqlite'
s=(folder/'SqliteStore.cs').read_text().replace('SqliteStore','BenchStore')
s=s.replace('public sealed class BenchStore : ITelltaleStore\n{','''public sealed class BenchStore : ITelltaleStore
{
    public static string Mode = "prepared";
    public static Action<string> Mark = _ => {};
    public static Action Tick = () => {};
    static IEnumerable<T> Observe<T>(IEnumerable<T> items){ foreach(var item in items){ Tick(); yield return item; } }
''')
s=s.replace('var digest = DigestOf(await ReadRawAsync(connection, transaction, cancellationToken));','''Mark("read"); var data = await ReadRawAsync(connection, transaction, cancellationToken);
        Mark("digest"); var digest = DigestOf(data); Mark("commit");''')
# Fixed SQL and projections from the base revision. Fail if the positional recipe changes shape.
tables=['issue','change','sprint','status','sprint_window','status_interval','issue_cycle','membership_interval','sprint_status_time','board_status','first_commit_issue','first_commit_source']
seen=[]
def adapt(m):
    block=m[0]; table=re.search(r'INSERT INTO (\w+) ',block)
    if not table or table[1] not in tables: return block
    name=table[1]; seen.append(name)
    prefix,params=block.split('            [',1)
    params,expr=params.split('],\n',1)
    names=re.findall(r'"@(\w+)"',params)
    seq,body=expr.split('new object?[]',1)
    vals=[v.strip() for v in body.split('{',1)[1].split('}')[0].split(',') if v.strip()]
    assert len(names)==len(vals),(name,names,vals)
    sql=prefix.split('transaction,\n',1)[1].rstrip()[:-1]
    named=', '.join('@'+n+' = '+v for n,v in zip(names,vals))
    use='Mode == "named"' if name not in ('issue','sprint','status','first_commit_issue') else 'Mode != "prepared"'
    if name in ('change','first_commit_issue'):
        block=block.replace(seq.strip(), 'Observe('+seq.strip()).replace('}),\n','})),\n')
    proj=seq.strip()+' new { '+named+' })'
    if name in ('change','first_commit_issue'): proj='Observe('+proj+')'
    return f'''Mark("{name}");
        if ({use})
            await connection.ExecuteAsync(Command(cancellationToken,
{sql},
                {proj}, transaction));
        else
            {block}
        Mark("other");'''
s=re.sub(r'await ExecuteForEachRowAsync\(.*?cancellationToken\);',adapt,s,flags=re.S)
assert set(seen)==set(tables),seen
(folder/'BenchStore.cs').write_text(s)
