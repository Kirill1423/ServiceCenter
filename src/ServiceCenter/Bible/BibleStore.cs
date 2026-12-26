using System.IO;
using Microsoft.Data.Sqlite;

namespace ServiceCenter;
public sealed class BibleStore
{
    readonly string connectionString;readonly object writerGate=new();
    public BibleStore(string directory)
    {
        Directory.CreateDirectory(directory);connectionString=new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"bible.db"),DefaultTimeout=10}.ToString();using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="""
        PRAGMA journal_mode=WAL;
        CREATE TABLE IF NOT EXISTS translations(id TEXT PRIMARY KEY,name TEXT NOT NULL,shortname TEXT NOT NULL,language TEXT NOT NULL,copyright TEXT NOT NULL,source TEXT NOT NULL,warning TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS books(translation TEXT NOT NULL,book TEXT NOT NULL,name TEXT NOT NULL,aliases TEXT NOT NULL,sort INTEGER NOT NULL,chapters INTEGER NOT NULL,PRIMARY KEY(translation,book));
        CREATE TABLE IF NOT EXISTS verses(translation TEXT NOT NULL,book TEXT NOT NULL,chapter INTEGER NOT NULL,verse INTEGER NOT NULL,body TEXT NOT NULL,UNIQUE(translation,book,chapter,verse));
        CREATE VIRTUAL TABLE IF NOT EXISTS bible_search USING fts5(translation UNINDEXED,book UNINDEXED,chapter UNINDEXED,verse UNINDEXED,body);
        PRAGMA user_version=1;
        """;cmd.ExecuteNonQuery();
    }
    SqliteConnection Open(){var c=new SqliteConnection(connectionString);c.Open();return c;}
    public string Import(BibleImportData data,CancellationToken token=default)
    {
        lock(writerGate)
        {
            using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="SELECT id FROM translations WHERE source=$s OR id=$id";cmd.Parameters.AddWithValue("$s",data.Source);cmd.Parameters.AddWithValue("$id",data.Id);var old=new List<string>();using(var r=cmd.ExecuteReader())while(r.Read())old.Add(r.GetString(0));
            foreach(string id in old){cmd.Parameters.Clear();cmd.Parameters.AddWithValue("$id",id);cmd.CommandText="DELETE FROM bible_search WHERE translation=$id;DELETE FROM verses WHERE translation=$id;DELETE FROM books WHERE translation=$id;DELETE FROM translations WHERE id=$id;";cmd.ExecuteNonQuery();}
            cmd.Parameters.Clear();cmd.CommandText="INSERT INTO translations VALUES($id,$name,$short,$language,$copyright,$source,$warning)";cmd.Parameters.AddWithValue("$id",data.Id);cmd.Parameters.AddWithValue("$name",data.Name);cmd.Parameters.AddWithValue("$short",data.ShortName);cmd.Parameters.AddWithValue("$language",data.Language);cmd.Parameters.AddWithValue("$copyright",data.Copyright);cmd.Parameters.AddWithValue("$source",data.Source);cmd.Parameters.AddWithValue("$warning",data.Warning);cmd.ExecuteNonQuery();
            cmd.Parameters.Clear();cmd.CommandText="INSERT INTO books VALUES($id,$book,$name,$aliases,$sort,$chapters)";foreach(string key in new[]{"$id","$book","$name","$aliases","$sort","$chapters"})cmd.Parameters.Add(new SqliteParameter(key,""));cmd.Prepare();
            foreach(var book in data.Books){token.ThrowIfCancellationRequested();cmd.Parameters[0].Value=data.Id;cmd.Parameters[1].Value=book.Key;cmd.Parameters[2].Value=book.Name;cmd.Parameters[3].Value=book.Aliases;cmd.Parameters[4].Value=book.Order;cmd.Parameters[5].Value=book.Chapters;cmd.ExecuteNonQuery();}
            cmd.Parameters.Clear();cmd.CommandText="INSERT INTO verses VALUES($id,$book,$chapter,$verse,$body);INSERT INTO bible_search VALUES($id,$book,$chapter,$verse,$norm)";foreach(string key in new[]{"$id","$book","$chapter","$verse","$body","$norm"})cmd.Parameters.Add(new SqliteParameter(key,""));cmd.Prepare();
            foreach(var verse in data.Verses){token.ThrowIfCancellationRequested();cmd.Parameters[0].Value=data.Id;cmd.Parameters[1].Value=verse.Book;cmd.Parameters[2].Value=verse.Chapter;cmd.Parameters[3].Value=verse.Number;cmd.Parameters[4].Value=verse.Text;cmd.Parameters[5].Value=BibleText.Normalize(verse.Text);cmd.ExecuteNonQuery();}token.ThrowIfCancellationRequested();tx.Commit();return data.Id;
        }
    }
    public List<BibleTranslation> Translations()
    {
        using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT id,name,shortname,language,copyright,source,warning,(SELECT count(*) FROM books b WHERE b.translation=t.id),(SELECT count(*) FROM verses v WHERE v.translation=t.id) FROM translations t ORDER BY name";using var r=cmd.ExecuteReader();var result=new List<BibleTranslation>();while(r.Read())result.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetInt32(7),r.GetInt32(8)));return result;
    }
    public List<BibleBook> Books(string translation)
    {
        using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT book,name,aliases,sort,chapters FROM books WHERE translation=$id ORDER BY sort";cmd.Parameters.AddWithValue("$id",translation);using var r=cmd.ExecuteReader();var result=new List<BibleBook>();while(r.Read())result.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetInt32(4)));return result;
    }
    public List<BibleVerse> Chapter(string translation,string book,int chapter)
    {
        using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT book,chapter,verse,body FROM verses WHERE translation=$id AND book=$book AND chapter=$chapter ORDER BY verse";cmd.Parameters.AddWithValue("$id",translation);cmd.Parameters.AddWithValue("$book",book);cmd.Parameters.AddWithValue("$chapter",chapter);using var r=cmd.ExecuteReader();var rows=new List<BibleVerse>();while(r.Read())rows.Add(ReadVerse(r));return rows;
    }
    public BibleVerse? Verse(string translation,string book,int chapter,int verse)
    {
        using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT book,chapter,verse,body FROM verses WHERE translation=$id AND book=$book AND chapter=$chapter AND verse=$verse";cmd.Parameters.AddWithValue("$id",translation);cmd.Parameters.AddWithValue("$book",book);cmd.Parameters.AddWithValue("$chapter",chapter);cmd.Parameters.AddWithValue("$verse",verse);using var r=cmd.ExecuteReader();return r.Read()?ReadVerse(r):null;
    }
    static BibleVerse ReadVerse(SqliteDataReader r)=>new(r.GetString(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3));
    public BibleVerse? AdjacentVerse(string translation,BibleVerse current,int direction)
    {
        if(direction is not (-1 or 1))throw new ArgumentOutOfRangeException(nameof(direction));
        using var c=Open();using var cmd=c.CreateCommand();
        string compare=direction>0?">":"<",order=direction>0?"ASC":"DESC";
        cmd.Parameters.AddWithValue("$id",translation);
        cmd.Parameters.AddWithValue("$book",current.Book);
        cmd.Parameters.AddWithValue("$chapter",current.Chapter);
        cmd.Parameters.AddWithValue("$verse",current.Number);
        // Seek inside the existing (translation,book,chapter,verse) index first.
        cmd.CommandText=$"""
        SELECT book,chapter,verse,body FROM verses
        WHERE translation=$id AND book=$book AND (chapter,verse) {compare} ($chapter,$verse)
          AND trim(body)<>''
        ORDER BY chapter {order},verse {order} LIMIT 1
        """;
        using(var reader=cmd.ExecuteReader())if(reader.Read())return ReadVerse(reader);

        // At a book boundary, order only the books and skip books without printable text.
        cmd.CommandText=$"""
        SELECT book,chapter,verse,body FROM verses
        WHERE translation=$id AND book=(
            SELECT b.book FROM books b
            WHERE b.translation=$id AND b.sort {compare}
                (SELECT sort FROM books WHERE translation=$id AND book=$book)
              AND EXISTS(SELECT 1 FROM verses v WHERE v.translation=$id AND v.book=b.book AND trim(v.body)<>'')
            ORDER BY b.sort {order} LIMIT 1
        ) AND trim(body)<>''
        ORDER BY chapter {order},verse {order} LIMIT 1
        """;
        using var next=cmd.ExecuteReader();return next.Read()?ReadVerse(next):null;
    }
    public (List<BibleVerse> Rows,int Total) Search(string translation,string query,bool phrase,int page=0,CancellationToken token=default)
    {
        string norm=BibleText.Normalize(query);if(norm.Length==0)return(new(),0);if(norm.Length>250)throw new InvalidDataException("Слишком длинный запрос / Задовгий запит");string match=phrase||query.Trim().StartsWith('"')?"\""+norm+"\"":string.Join(" AND ",norm.Split(' ').Select(w=>"\""+w+"\"*"));
        using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT count(*) FROM bible_search WHERE bible_search MATCH $q AND translation=$id";cmd.Parameters.AddWithValue("$q",match);cmd.Parameters.AddWithValue("$id",translation);token.ThrowIfCancellationRequested();int total=Convert.ToInt32(cmd.ExecuteScalar());
        cmd.CommandText="SELECT v.book,v.chapter,v.verse,v.body FROM bible_search s JOIN verses v ON v.translation=s.translation AND v.book=s.book AND v.chapter=s.chapter AND v.verse=s.verse JOIN books b ON b.translation=v.translation AND b.book=v.book WHERE bible_search MATCH $q AND s.translation=$id ORDER BY b.sort,v.chapter,v.verse LIMIT 100 OFFSET $offset";cmd.Parameters.AddWithValue("$offset",Math.Max(0,page)*100);using var r=cmd.ExecuteReader();var rows=new List<BibleVerse>();while(r.Read()){token.ThrowIfCancellationRequested();rows.Add(ReadVerse(r));}return(rows,total);
    }
    // One indexed search for overlapping three-word phrases, restricted to the selected translation.
    internal List<BibleVerse> SermonCandidates(string id,string[] words,CancellationToken token)
    {
        var terms=new HashSet<string>();
        for(int i=2;i<words.Length;i++)
        {
            var phrase=string.Join(" ",words,i-2,3);
            if(phrase.Length is >=8 and <=180&&!phrase.Any(char.IsDigit))terms.Add("\""+phrase+"\"");
        }
        if(terms.Count==0)return [];
        using var c=Open();using var cmd=c.CreateCommand();
        cmd.CommandText="SELECT v.book,v.chapter,v.verse,v.body FROM bible_search s JOIN verses v ON v.translation=s.translation AND v.book=s.book AND v.chapter=s.chapter AND v.verse=s.verse WHERE bible_search MATCH $q AND s.translation=$id ORDER BY s.rank LIMIT 80";
        cmd.Parameters.AddWithValue("$q",string.Join(" OR ",terms));cmd.Parameters.AddWithValue("$id",id);
        token.ThrowIfCancellationRequested();
        using var reader=cmd.ExecuteReader();
        var results=new List<BibleVerse>();
        while(reader.Read()){token.ThrowIfCancellationRequested();results.Add(ReadVerse(reader));}
        return results;
    }
    public void Remove(string id)
    {
        lock(writerGate){using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText="DELETE FROM bible_search WHERE translation=$id;DELETE FROM verses WHERE translation=$id;DELETE FROM books WHERE translation=$id;DELETE FROM translations WHERE id=$id;";cmd.Parameters.AddWithValue("$id",id);cmd.ExecuteNonQuery();tx.Commit();}
    }
}
