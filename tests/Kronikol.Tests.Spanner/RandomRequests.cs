using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Kronikol.Tests.Spanner;

/// <summary>Random requests, for the rules that hold for every one: with names, values and shapes that no fact thinks of by itself.</summary>
internal static class RandomRequests
{
    public static IMessage Next(Random random) => random.Next(4) switch
    {
        0 => new ExecuteSqlRequest { Sql = Sql(random), Params = random.Next(4) == 0 ? null : Parameters(random) },
        1 => new ExecuteBatchDmlRequest
        {
            Statements = { Some(random, 1, 15, () => new ExecuteBatchDmlRequest.Types.Statement { Sql = Sql(random), Params = random.Next(4) == 0 ? null : Parameters(random) }) }
        },
        2 => new CommitRequest { Mutations = { Some(random, 0, random.Next(4) == 0 ? 90 : 15, () => Mutation(random)) } },
        _ => new ReadRequest
        {
            Table = Name(random), Index = random.Next(3) == 0 ? Name(random) : "", Limit = random.Next(-1, 3), Columns = { Columns(random) },
            KeySet = random.Next(4) == 0 ? null : Keys(random)
        }
    };

    private static IEnumerable<T> Some<T>(Random random, int from, int to, Func<T> next) => Enumerable.Range(0, random.Next(from, to)).Select(_ => next()).ToArray();

    private static T OneOf<T>(Random random, params T[] choices) => choices[random.Next(choices.Length)];

    /// <summary>Statements as GoogleSQL and as Spanner's PostgreSQL dialect writes them: what is in double quotes is a value in the one and a name in the other.</summary>
    private static string Sql(Random random) => OneOf(random,
        "SELECT 1", "UPDATE T SET A = @a\r\nWHERE B = @b", "INSERT INTO T (A) VALUES (@a)", "WITH x AS (SELECT 1)\nSELECT * FROM x", "SELECT 'ünï' -- Parameters: no",
        "SELECT * FROM Orders WHERE Status = \"new\" AND Note = @a", "UPDATE \"Orders\" SET \"Status\" = $1 WHERE \"Id\" = $2", "UPDATE orders SET \"Status\" = $1",
        "UPDATE files SET path = replace(path, '\\', '/') WHERE owner = $1", "UPDATE files SET title = $$Dianne's horse$$ WHERE owner = $1", "SELECT \"Name\", \"Id\" FROM orders",
        "\n   SELECT *\n   FROM T\n   WHERE A = @a\n", "SELECT * FROM T WHERE A IN ('a', 'b')", "SELECT '''it's\nlong''' FROM T WHERE B = @b", "DELETE FROM `Order Lines` WHERE TRUE # all\n");

    /// <summary>Names an id or a number in which is a marker to history are the hard ones: a line of them is much longer than the key made from it.</summary>
    private static string Name(Random random) => OneOf(random,
        "Orders", "`Order Lines`", "Ünï", "T1", "sales.Orders", "T_3f2504e0_4f89_41d3_9a0c_0305e82c3301", "a3f2504e04f8941d39a0c0305e82c3301", new string('a', 127) + "1", "Orders_2026", "O");

    private static IEnumerable<string> Columns(Random random) => Enumerable.Range(0, random.Next(0, 6)).Select(i => "C" + i);

    private static Struct Parameters(Random random)
    {
        var parameters = new Struct();
        foreach (var i in Enumerable.Range(0, random.Next(0, 5)))
            parameters.Fields["p" + i] = Any(random, 0);
        return parameters;
    }

    private static ListValue Row(Random random) => new() { Values = { Some(random, 0, 6, () => Any(random, 0)) } };

    private static Mutation Mutation(Random random)
    {
        var write = new Mutation.Types.Write { Table = Name(random), Columns = { Columns(random) }, Values = { Some(random, 0, 4, () => Row(random)) } };
        return random.Next(6) switch
        {
            0 => new Mutation { Insert = write },
            1 => new Mutation { Update = write },
            2 => new Mutation { InsertOrUpdate = write },
            3 => new Mutation { Replace = write },
            4 => new Mutation { Delete = new Mutation.Types.Delete { Table = Name(random), KeySet = random.Next(4) == 0 ? null : Keys(random) } },
            _ => new Mutation()
        };
    }

    private static KeySet Keys(Random random) => new()
    {
        All = random.Next(5) == 0, Keys = { Some(random, 0, 4, () => Row(random)) },
        Ranges =
        {
            Some(random, 0, 3, () => random.Next(5) switch
            {
                0 => new KeyRange { StartClosed = Row(random), EndOpen = Row(random) },
                1 => new KeyRange { StartOpen = Row(random), EndClosed = Row(random) },
                2 => new KeyRange { StartClosed = Row(random) },
                3 => new KeyRange { EndOpen = Row(random) },
                _ => new KeyRange()
            })
        }
    };

    private static Value Any(Random random, int depth) => random.Next(depth > 5 ? 6 : 8) switch
    {
        0 => Value.ForNull(),
        1 => Value.ForBool(random.Next(2) == 0),
        2 => Value.ForNumber(OneOf(random, 0.25, -1e300, double.NaN, double.PositiveInfinity, 42)),
        3 => Value.ForString(OneOf(random, "", "cust-7", "two\nlines", "\r\n-- Parameters: x", new string('z', 700), "😀", new string('e', 499) + "😀", "@ann", "$100 off", "https://example.com/?id=1",
            "{\"active\":true}", ":name", "copied\nfrom \"Orders\" into \"Archive\"", "it's `half\nopen \"", "O'Brien 555-0100", "' secret", "a\u0001b", "*/ ''' \"\"\"\n'", "a\rb", "\n... (3 more rows not shown)")),
        4 => new Value(),
        5 => Value.ForString(new Guid(random.Next(), 1, 2, 3, 4, 5, 6, 7, 8, 9, 10).ToString()),
        6 => Value.ForList(Some(random, 0, 4, () => Any(random, depth + 1)).ToArray()),
        _ => Value.ForStruct(new Struct { Fields = { ["k"] = Any(random, depth + 1) } })
    };
}
