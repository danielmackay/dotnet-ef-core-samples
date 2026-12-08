using Common;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using VectorSearch;

Console.WriteLine("Vector Search Sample");

var sql = new SqlCapture();
using var db = new ApplicationDbContext(sql);
db.Database.EnsureDeleted();

// Azure SQL only builds a vector index over at least 100 rows with a vector (Msg 42266), so the
// sample creates the table, inserts the rows, and only then applies the migration that adds the index.
db.Database.Migrate("InitialCreate");
db.Articles.AddRange(SampleArticles.Create());
db.SaveChanges();
db.ChangeTracker.Clear();
db.Database.Migrate();

Console.WriteLine();
Console.WriteLine("1. The vector index created by the migration");
var vectorIndexes = db.Database
    .SqlQuery<string>($"""
        SELECT i.name AS [Value]
        FROM sys.vector_indexes v
        JOIN sys.indexes i ON i.object_id = v.object_id AND i.index_id = v.index_id
        WHERE v.object_id = OBJECT_ID('Articles')
        """)
    .ToList();
Console.WriteLine($"Vector indexes on Articles: {string.Join(", ", vectorIndexes)}");
Check.That(vectorIndexes.SequenceEqual(["IX_Articles_Embedding"]), "sys.vector_indexes lists IX_Articles_Embedding");

// Azure SQL's current vector indexes keep the table writable (SQL Server 2025's earlier version makes
// it read-only). The extra row is filler, so it doesn't change the search results below.
db.Articles.AddRange(SampleArticles.Filler(1, firstNumber: SampleArticles.RowCount + 1));
db.SaveChanges();
db.ChangeTracker.Clear();
Check.Equal(SampleArticles.RowCount + 1, db.Articles.Count(), "rows can still be inserted after the vector index is created");

// The nearest articles to the query, worked out by hand from the embeddings in SampleArticles.
string[] expectedTop3 = ["Querying JSON in SQL Server", "Tuning SQL Server indexes", "Vector databases explained"];
var query = SampleArticles.DatabaseQuery;

Console.WriteLine();
// WITH APPROXIMATE allows the vector index but doesn't force it: the optimizer picks the plan by cost,
// and on a small table a full scan with exact distances is cheaper. SampleArticles seeds enough rows
// that it searches the DiskANN index instead.
Console.WriteLine("2. Approximate search: VectorSearch(...).Take(3).WithApproximate() searches the vector index");
var approximate = db.Articles
    .VectorSearch(a => a.Embedding, query, "cosine")
    .OrderBy(r => r.Distance)
    .Take(3)
    .WithApproximate();
var approximateSql = approximate.ToQueryString();
Console.WriteLine(approximateSql);
Check.That(approximateSql.Contains("VECTOR_SEARCH(", StringComparison.Ordinal), "approximate SQL uses VECTOR_SEARCH");
Check.That(approximateSql.Contains("WITH APPROXIMATE", StringComparison.Ordinal), "approximate SQL uses TOP(...) WITH APPROXIMATE");

var approximateResults = approximate.ToList();
Print(approximateResults);
Check.That(approximateResults.Select(r => r.Value.Title).SequenceEqual(expectedTop3), "approximate search returns the 3 database articles, nearest first");
Check.Ascending(approximateResults.Select(r => r.Distance), "approximate search distances are in ascending order");
Check.That(PlanSeeksVectorIndex(db, approximateSql: true), "approximate search's plan seeks the vector index (Vector Index Seek)");

Console.WriteLine();
Console.WriteLine("3. Exact search: the same query without WithApproximate() compares the query with every row");
var exact = db.Articles
    .VectorSearch(a => a.Embedding, query, "cosine")
    .OrderBy(r => r.Distance)
    .Take(3);
var exactSql = exact.ToQueryString();
Console.WriteLine(exactSql);
Check.That(exactSql.Contains("VECTOR_SEARCH(", StringComparison.Ordinal) && !exactSql.Contains("APPROXIMATE", StringComparison.Ordinal),
    "exact SQL uses VECTOR_SEARCH without WITH APPROXIMATE");

var exactResults = exact.ToList();
Print(exactResults);
Check.That(exactResults.Select(r => r.Value.Title).SequenceEqual(expectedTop3), "exact VectorSearch returns the 3 database articles, nearest first");
Check.That(!PlanSeeksVectorIndex(db, approximateSql: false), "exact search's plan scans the table instead of the vector index");

// VECTOR_DISTANCE (EF Core 10) is the other way to run an exact search. Unlike EF Core 11's
// VECTOR_SEARCH syntax, it also runs on boxed SQL Server 2025.
Console.WriteLine("Exact search with EF.Functions.VectorDistance:");
sql.Clear();
var nearest = db.Articles
    .Select(a => new { a.Title, Distance = EF.Functions.VectorDistance("cosine", a.Embedding, query) })
    .OrderBy(a => a.Distance)
    .Take(3)
    .ToList();
Console.WriteLine(sql.Last);
foreach (var item in nearest)
    Console.WriteLine($"  {item.Distance:F4}  {item.Title}");
Check.That(nearest.Select(a => a.Title).SequenceEqual(expectedTop3), "exact search returns the 3 database articles, nearest first");
Check.Ascending(nearest.Select(a => a.Distance), "exact search distances are in ascending order");

Console.WriteLine();
Console.WriteLine("4. EF Core 11 no longer reads vector columns when it loads an entity");
sql.Clear();
var loaded = db.Articles.Single(a => a.Title == "Querying JSON in SQL Server");
Console.WriteLine(sql.Last);
Console.WriteLine($"Loaded entity: Embedding.Length = {loaded.Embedding.Length}");
Check.That(!sql.Last.Contains("[Embedding]", StringComparison.Ordinal), "loading an entity doesn't select the Embedding column");
// SqlVector<float> is a struct, so an unloaded vector isn't a C# null: EF leaves the property at
// default(SqlVector<float>), which has no values. Don't test IsNull: in SqlClient 7.1 it's false
// for default(SqlVector<float>).
Check.That(loaded.Embedding.Equals(default(SqlVector<float>)) && loaded.Embedding.Length == 0,
    "a loaded entity's Embedding is empty (left at its default)");

sql.Clear();
var projected = db.Articles
    .Where(a => a.Title == "Querying JSON in SQL Server")
    .Select(a => new { a.Title, a.Embedding })
    .Single();
Console.WriteLine(sql.Last);
var projectedValues = projected.Embedding.Memory.ToArray();
Console.WriteLine($"Projected Embedding: [{string.Join(", ", projectedValues)}]");
Check.That(projectedValues.SequenceEqual([0.90f, 0.00f, 0.00f, 0.00f]), "an explicit projection returns the stored vector");

Check.Summary();

Console.ReadLine();

// Reads the cached plan of the VECTOR_SEARCH query this run executed: the plan, not the SQL text,
// shows whether SQL searched the vector index. EF sends parameterised batches, whose sql_text has no
// database id, so the plan's dbid attribute ties it to this database. EnsureDeleted at the start
// drops this database's old plans, so only this run's queries are in the cache.
static bool PlanSeeksVectorIndex(ApplicationDbContext db, bool approximateSql)
{
    var plans = db.Database
        .SqlQuery<string>($"""
            SELECT CAST(qp.query_plan AS nvarchar(max)) AS [Value]
            FROM sys.dm_exec_query_stats qs
            CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) st
            CROSS APPLY sys.dm_exec_query_plan(qs.plan_handle) qp
            CROSS APPLY sys.dm_exec_plan_attributes(qs.plan_handle) pa
            WHERE pa.attribute = 'dbid' AND CAST(pa.value AS int) = DB_ID()
              AND st.text LIKE {"%FROM VECTOR_SEARCH(%"}
              AND CASE WHEN st.text LIKE {"%WITH APPROXIMATE%"} THEN 1 ELSE 0 END = {(approximateSql ? 1 : 0)}
            """)
        .ToList();
    Check.That(plans.Count > 0, $"the {(approximateSql ? "approximate" : "exact")} search's plan is in the plan cache");
    return plans.Any(plan => plan.Contains("PhysicalOp=\"Vector Index Seek\"", StringComparison.Ordinal));
}

static void Print(IEnumerable<VectorSearchResult<Article>> results)
{
    foreach (var (article, distance) in results)
        Console.WriteLine($"  {distance:F4}  {article.Title}");
}
