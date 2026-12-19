// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using Microsoft.Data.Sqlite;

namespace ServiceCenter.Updates;

internal static class UpdateBackup
{
    internal static string Save(string root,string version,CancellationToken token)
    {
        string path=Path.Combine(root,"backups","updates",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+version+"-"+Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        foreach(string file in new[]{"state.json","state.json.bak","jarvis.dpapi"})
        {
            token.ThrowIfCancellationRequested();
            var input=Path.Combine(root,file);
            if(file=="state.json"||File.Exists(input))File.Copy(input,Path.Combine(path,file));
        }
        // Reconstruct committed SQLite state including pending WAL transactions.
        foreach(var file in new[]{"library.db","bible.db",Path.Combine("library-review","review.db")})
        {
            token.ThrowIfCancellationRequested();
            string input=Path.Combine(root,file),output=Path.Combine(path,file);
            if(!File.Exists(input))continue;
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=input,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=10}.ToString());
            using var copy=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=output,Pooling=false}.ToString());
            db.Open();copy.Open();db.BackupDatabase(copy);
            using var verify=copy.CreateCommand();verify.CommandText="PRAGMA quick_check";
            if(verify.ExecuteScalar() as string!="ok")throw new InvalidDataException("SQLite · "+file);
        }
        token.ThrowIfCancellationRequested();
        File.WriteAllText(Path.Combine(path,"complete.txt"),version);
        return path;
    }
}
