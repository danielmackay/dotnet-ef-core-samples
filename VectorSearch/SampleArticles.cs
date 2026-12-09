using Microsoft.Data.SqlTypes;

namespace VectorSearch;

/// <summary>
/// Fixed sample data with hand-picked embeddings, so the sample runs offline and gives the same
/// results on every run. A real app gets embeddings from an embedding model (hundreds or thousands
/// of dimensions). Here each of the 4 dimensions stands for one topic:
/// [databases, cooking, travel, space].
/// </summary>
public static class SampleArticles
{
    public const int Dimensions = 4;

    /// <summary>The embedding of the search text "how do I make my database queries faster?".</summary>
    public static readonly SqlVector<float> DatabaseQuery = Vector(1.00f, 0.00f, 0.00f, 0.05f);

    /// <summary>
    /// How many rows the sample seeds. Azure SQL won't build a vector index on fewer than 100 rows
    /// (Msg 42266), and on a few hundred rows the optimizer still prefers scanning the table to
    /// searching the index, because a scan of a small table is cheaper. At this size it picks the
    /// index, so the approximate search below really is an approximate nearest-neighbour search.
    /// </summary>
    public const int RowCount = 5000;

    /// <summary>The hand-picked articles followed by filler, <see cref="RowCount"/> rows in all.</summary>
    public static Article[] Create()
    {
        var handPicked = HandPicked();
        return [.. handPicked, .. Filler(RowCount - handPicked.Length)];
    }

    /// <summary>
    /// Filler with a distinct embedding per row. Duplicate vectors make the DiskANN graph a poor
    /// guide to the nearest neighbours, so the approximate search would miss them; spread-out,
    /// unique vectors keep its recall in line with the exact search.
    /// Each filler vector is at most 80% "databases" (cosine similarity to <see cref="DatabaseQuery"/>
    /// of at most about 0.85, a distance of at least 0.15), so it can never displace the three
    /// database articles, whose distances are below 0.08. Each row seeds its own Random, so every
    /// run inserts the same rows.
    /// </summary>
    public static Article[] Filler(int count, int firstNumber = 1) =>
    [
        .. Enumerable.Range(firstNumber, count).Select(n => new Article
        {
            Title = $"Filler article {n}",
            Body = "Padding so the table is large enough for SQL to search the vector index.",
            Embedding = FillerEmbedding(new Random(n)),
        }),
    ];

    private static SqlVector<float> FillerEmbedding(Random random)
    {
        var cooking = 0.05f + random.NextSingle();
        var travel = 0.05f + random.NextSingle();
        var space = 0.05f + random.NextSingle();
        var otherTopics = MathF.Sqrt(cooking * cooking + travel * travel + space * space);

        // databases / |v| <= 0.8 when databases <= (0.8 / 0.6) * |other topics|.
        var databases = random.NextSingle() * 0.8f / 0.6f * otherTopics;
        return Vector(databases, cooking, travel, space);
    }

    private static Article[] HandPicked() =>
    [
        new() { Title = "Tuning SQL Server indexes", Body = "How indexes speed up database queries and when to rebuild them.", Embedding = Vector(0.95f, 0.05f, 0.00f, 0.10f) },
        new() { Title = "Vector databases explained", Body = "Storing embeddings in a database and searching them by similarity.", Embedding = Vector(0.85f, 0.00f, 0.00f, 0.40f) },
        new() { Title = "Sourdough bread at home", Body = "Feeding a starter and baking a crusty loaf in your own kitchen.", Embedding = Vector(0.00f, 0.95f, 0.15f, 0.00f) },
        new() { Title = "Street food in Bangkok", Body = "A travel guide to the best noodle and curry stalls in the city.", Embedding = Vector(0.00f, 0.70f, 0.70f, 0.00f) },
        new() { Title = "Backpacking through Patagonia", Body = "Trails, huts and weather tips for a hiking trip at the end of the world.", Embedding = Vector(0.00f, 0.05f, 0.95f, 0.10f) },
        new() { Title = "Life on the International Space Station", Body = "What astronauts eat, how they sleep and how they exercise in orbit.", Embedding = Vector(0.05f, 0.10f, 0.20f, 0.95f) },
        new() { Title = "Querying JSON in SQL Server", Body = "Fast database queries over JSON documents with JSON functions and indexes.", Embedding = Vector(0.90f, 0.00f, 0.00f, 0.00f) },
        new() { Title = "Rocket fuel chemistry", Body = "Why rockets burn liquid hydrogen and what that means for space travel.", Embedding = Vector(0.10f, 0.20f, 0.00f, 0.90f) },
    ];

    private static SqlVector<float> Vector(params float[] values) => new(values);
}
