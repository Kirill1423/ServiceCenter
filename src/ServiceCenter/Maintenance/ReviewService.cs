// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Maintenance;
using ServiceCenter.Comparison;

namespace ServiceCenter;

public sealed partial class LibraryService
{
    internal async Task<Song[]> ReviewFiles(CancellationToken token)
    {
        await scanner.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            Scan(token);
            return List().Where(s=>SongComparison.Supported(s.Path)).ToArray();
        }
        finally
        {
            scanner.Release();
            if(Interlocked.Exchange(ref pending,0)==1)Trigger();
        }
    }
    // Only library records are modified. Queues and the original presentations are independent.
    internal void MarkReviewed(Inspection[] group,Inspection selected,bool trash)
    {
        if(!group.Contains(selected)||!selected.Registered||trash&&selected.Preferred||!trash&&selected.Deck==null)
            throw new InvalidOperationException();
        using var guard=selected.Hash==""?null:new FileStream(selected.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(guard!=null&&Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(guard))!=selected.Hash||
            guard==null&&File.Exists(selected.Path))
            throw new IOException("Файл изменился. Повторите проверку / Файл змінився. Повторіть перевірку");
        lock(gate)
        {
            using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;
            var path=cmd.Parameters.Add("$path",Microsoft.Data.Sqlite.SqliteType.Text);
            path.Value=selected.Path;
            cmd.CommandText="SELECT COUNT(*) FROM songs WHERE path=$path AND deleted=0";
            if(!roots.Any(root=>Within(selected.Path,root))||(long)cmd.ExecuteScalar()! !=1)
                throw new IOException("Обновите список библиотеки / Оновіть список бібліотеки");
            if(trash)
            {
                cmd.CommandText="UPDATE songs SET deleted=1 WHERE path=$path AND NOT EXISTS(SELECT 1 FROM preferred WHERE path=$path)";
                if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException();
            }
            else
            {
                cmd.CommandText="DELETE FROM preferred WHERE path=$path";
                foreach(var row in group){path.Value=row.Path;cmd.ExecuteNonQuery();}
                path.Value=selected.Path;cmd.CommandText="INSERT INTO preferred(path) VALUES($path)";cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
}
