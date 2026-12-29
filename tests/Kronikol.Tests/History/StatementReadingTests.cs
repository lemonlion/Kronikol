using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Tracking;
using static Kronikol.Constants.DependencyCategories;

namespace Kronikol.Tests.History;

/// <summary>
/// How rule 13 reads a statement (plans/HISTORY_SIZE_PLAN.md 5.4, #246): its first line with a marker for each value in it, however long the
/// value is and whatever line it ends on, by the dialect the call's category names. Until then two patterns looked for closed quotes in the
/// first 2,000 characters, and one apostrophe in a name, a comment or an escape put every value behind it in the ledger as it was sent.
/// </summary>
public class StatementReadingTests
{
    private const string Sent = "zqsent";

    internal static RequestResponseLog[] Call(string content, string category = SqlServer, string method = "Query")
    {
        var pair = Guid.NewGuid();
        RequestResponseLog Log(RequestResponseType type, string? body) => new("t", "t1", method, body, new Uri("sql:///Orders"), [], "Db", "Api", type, Guid.NewGuid(), pair, TrackingIgnore: false,
            StatusCode: type == RequestResponseType.Response ? HttpStatusCode.OK : null, DependencyCategory: category);
        return [Log(RequestResponseType.Request, content), Log(RequestResponseType.Response, null)];
    }

    /// <summary>What a statement adds to its call's line under a rule.</summary>
    internal static string Head(string content, string category = SqlServer, int version = InteractionShape.Version, string method = "Query") =>
        InteractionShape.Calls(Call(content, category, method), null, version).Single().Uri["/Orders ".Length..];

    /// <summary>Statements that hold what was sent, and what of each is in the call's line. ⏎ is a line break.</summary>
    public static TheoryData<string, string, string> Statements() => new()
    {
        // ── SQL Server: names in brackets, a doubled quote, comments that nest ──
        { SqlServer, "INSERT INTO T (a, b) VALUES (N'zqsent⏎more', 1)", "INSERT INTO T (a, b) VALUES (N'{s}', {n})" },
        { SqlServer, "UPDATE T SET n = 'it''s zqsent⏎more' WHERE Id = 1", "UPDATE T SET n = '{s}' WHERE Id = {n}" },
        { SqlServer, "SELECT * FROM [Owner's Table] WHERE n = 'zqsent'", "SELECT * FROM [Owner's Table] WHERE n = '{s}'" },
        { SqlServer, "SELECT * FROM [Owner's Table] WHERE n = 'zqsent⏎more' AND m = 1", "SELECT * FROM [Owner's Table] WHERE n = '{s}' AND m = {n}" },
        { SqlServer, "SELECT [a--b], [a/*b], [a]]'b] FROM T WHERE n = 'zqsent⏎more'", "SELECT [a--b], [a/*b], [a]]'b] FROM T WHERE n = '{s}'" },
        { SqlServer, "SELECT [Size \"], \"a--b\" FROM T WHERE n = 'zqsent⏎more'", "SELECT [Size \"], \"a--b\" FROM T WHERE n = '{s}'" },
        { SqlServer, "/* don't */ SELECT * FROM T WHERE n = 'zqsent'", "/* don't */ SELECT * FROM T WHERE n = '{s}'" },
        { SqlServer, "/* a /* b */ it's */ SELECT 'zqsent' x", "/* a /* b */ it's */ SELECT '{s}' x" },
        { SqlServer, "INSERT INTO #t VALUES ('zqsent')", "INSERT INTO #t VALUES ('{s}')" },
        { SqlServer, "SELECT 'zqsent' -- the owner's 'x", "SELECT '{s}' -- the owner's 'x" },
        { SqlServer, "[dbo].[P] 'zqsent⏎more', 2", "[dbo].[P] '{s}', {n}" },
        { SqlServer, "[dbo].[Owner's P] 'zqsent', 2", "[dbo].[Owner's P] '{s}', {n}" },
        { SqlServer, "{call dbo.P('zqsent')}", "{call dbo.P('{s}')}" },
        { SqlServer, "INSERT INTO T VALUES (\"zqsent\", 1)", "INSERT INTO T VALUES (\"{v}\", {n})" },
        { SqlServer, "INSERT INTO F VALUES (0x7A7173656E74, 1)", "INSERT INTO F VALUES ({bin}, {n})" },
        { SqlServer, "SELECT 1.5, -2.5e-3, 1E+20, 12345e78, t1.a2 FROM T5", "SELECT {n}, {n}, {n}, {id}, t1.a2 FROM T5" },
        { SqlServer, "SELECT 1234567e-1234-41e4-a716-446655440000, a50e8400-e29b-123e-1234-446655440000 'zqsent'", "SELECT {id}, {id} '{s}'" },
        { SqlServer, "EXEC sp_executesql N'SELECT zqsent', N'@p int', @p = N'zqsent⏎more', @q = 1", "EXEC sp_executesql N'{s}', N'{s}', @p = N'{s}', @q = {n}" },
        { SqlServer, "SELECT -5, CASE WHEN a BETWEEN -1 AND -2 THEN -3 ELSE -4 END FROM T", "SELECT {n}, CASE WHEN a BETWEEN {n} AND {n} THEN {n} ELSE {n} END FROM T" },
        { SqlServer, "EXEC dbo.SaveNote \"zqsent\", 1", "EXEC dbo.SaveNote \"{v}\", {n}" },
        { SqlServer, "EXEC \"dbo\".\"Save\" \"zqsent\"", "EXEC \"dbo\".\"Save\" \"{v}\"" },
        { SqlServer, "EXEC \"Save\" \"zqsent\"", "EXEC \"Save\" \"{v}\"" },
        // A minus behind an operand is no sign, whatever the operand is called; and without a sign a number stands by itself.
        { SqlServer, "UPDATE [S] SET [Qty] = [Qty]-1, Limit = Limit -5, value=value-5, a = -3 WHERE [Id] BETWEEN-5 AND-1", "UPDATE [S] SET [Qty] = [Qty]-{n}, Limit = Limit -{n}, value=value-{n}, a = {n} WHERE [Id] BETWEEN {n} AND {n}" },
        { SqlServer, "EXEC dbo.Move -5, -1", "EXEC dbo.Move {n}, {n}" },
        { SqlServer, "SELECT * FROM T WHERE a IN (N'zq', N'zqsent⏎more') AND b IN (1, 2, -3.5) AND c IN (@ids1,@ids2) AND d IN (@x, @y)", "SELECT * FROM T WHERE a IN (N'{s}') AND b IN ({n}) AND c IN (@ids1) AND d IN (@x, @y)" },
        { SqlServer, "SELECT 5E0, -7E0, 1.5E0, 0x, 12e4567, a - 1, a -1, -a, f(b) -1, 3 -2, a + -5, a || -5 FROM T", "SELECT {n}, {n}, {n}, {bin}, {n}, a - {n}, a -{n}, -a, f(b) -{n}, {n} -{n}, a + {n}, a || {n} FROM T" },
        // ── PostgreSQL: names in double quotes, E'' escapes, dollar quotes, whose code after DO and AS is a statement still ──
        { PostgreSQL, "SELECT * FROM \"Owner's\" WHERE n = 'zqsent' AND m = 1", "SELECT * FROM \"Owner's\" WHERE n = '{s}' AND m = {n}" },
        { PostgreSQL, "SELECT \"a\\\" FROM t WHERE n = 'zqsent⏎more'", "SELECT \"a\\\" FROM t WHERE n = '{s}'" },
        { PostgreSQL, "INSERT INTO t VALUES (E'it\\'s zqsent', 1)", "INSERT INTO t VALUES (E'{s}', {n})" },
        { PostgreSQL, "INSERT INTO t VALUES ('a\\', 'zqsent', 1)", "INSERT INTO t VALUES ('{s}', '{s}', {n})" },
        { PostgreSQL, "INSERT INTO t VALUES ($$it's zqsent⏎more$$, 1)", "INSERT INTO t VALUES ('{s}', {n})" },
        { PostgreSQL, "INSERT INTO t VALUES ($body$zqsent $$ $body$, $1)", "INSERT INTO t VALUES ('{s}', ${n})" },
        { PostgreSQL, "DO $$ BEGIN INSERT INTO t VALUES ('zqsent'); END $$", "DO $$ BEGIN INSERT INTO t VALUES ('{s}'); END $$" },
        { PostgreSQL, "CREATE FUNCTION f() RETURNS text AS $b$ SELECT $$it's zqsent$$ $b$ LANGUAGE sql", "CREATE FUNCTION f() RETURNS text AS $b$ SELECT '{s}' $b$ LANGUAGE sql" },
        { PostgreSQL, "/* a /* b */ it's */ SELECT 'zqsent'", "/* a /* b */ it's */ SELECT '{s}'" },
        { PostgreSQL, "SELECT $$zqsent$$ AS a, 1 AS $$zqsent$$", "SELECT '{s}' AS a, {n} AS '{s}'" },
        { PostgreSQL, "INSERT INTO t VALUES ('{\"a\":\"zqsent\",⏎\"b\":1}'::jsonb, 1)", "INSERT INTO t VALUES ('{s}'::jsonb, {n})" },
        { PostgreSQL, "SELECT * FROM t WHERE n IN ($$it's$$, 'zqsent', $1, $2, $q$zq$q$) AND a = 1", "SELECT * FROM t WHERE n IN ('{s}', ${n}, '{s}') AND a = {n}" },
        { PostgreSQL, "UPDATE \"Stock\" SET \"Free\" = \"OnHand\", n = 'zqsent'", "UPDATE \"Stock\" SET \"Free\" = \"OnHand\", n = '{s}'" },
        { PostgreSQL, "SELECT * FROM t WHERE (a, b) IN (SELECT \"A\", \"B\" FROM u WHERE c IN ('zqsent', 'zq'))", "SELECT * FROM t WHERE (a, b) IN (SELECT \"A\", \"B\" FROM u WHERE c IN ('{s}'))" },
        { PostgreSQL, "SELECT * FROM t WHERE n = ANY(ARRAY['zqsent', 'zq]\"sent']) AND m = 1", "SELECT * FROM t WHERE n = ANY(ARRAY['{s}']) AND m = {n}" },
        { PostgreSQL, "SELECT * FROM t WHERE a = $1 /*traceparent='00-5bd6-01',tracestate='zqsent'*/", "SELECT * FROM t WHERE a = ${n} /*traceparent='{s}',tracestate='{s}'*/" },
        { PostgreSQL, "/* the owner's note='zq\\'sent' */ SELECT 1", "/* the owner's note='{s}' */ SELECT {n}" },
        // ── MySQL: both quotes are values, a backslash escapes, names in backticks, # is a comment and -- one only before a space ──
        { MySQL, "INSERT INTO t VALUES ('it\\'s zqsent⏎more', \"zq \\\" sent\", 1)", "INSERT INTO t VALUES ('{s}', \"{v}\", {n})" },
        { MySQL, "SELECT * FROM `Owner's` WHERE n = 'zqsent' AND \"zqsent\" = m", "SELECT * FROM `Owner's` WHERE n = '{s}' AND \"{v}\" = m" },
        { MySQL, "UPDATE t SET a = 5--3, n = 'zqsent⏎more', b = 1", "UPDATE t SET a = {n}-{n}, n = '{s}', b = {n}" },
        { MySQL, "# the owner's query⏎SELECT 'zqsent'", "# the owner's query" },
        { MySQL, "CALL p(\"zqsent\")", "CALL p(\"{v}\")" },
        { MySQL, "SELECT * FROM t WHERE n = \"it's\" AND m = 'zqsent'", "SELECT * FROM t WHERE n = \"{v}\" AND m = '{s}'" },
        { MySQL, "SELECT * FROM t WHERE n BETWEEN \"zqsent\" AND \"zqsent\"", "SELECT * FROM t WHERE n BETWEEN \"{v}\" AND \"{v}\"" },
        { MySQL, "UPDATE t SET a = \"say \"\"zqsent\"\" now\", b = 1", "UPDATE t SET a = \"{v}\", b = {n}" },
        { MySQL, "INSERT INTO t (a) VALUE (\"zqsent\")", "INSERT INTO t (a) VALUE (\"{v}\")" },
        // A table in double quotes says that they hold names here, as under ANSI_QUOTES; a string behind a function's FROM does not.
        { MySQL, "SELECT \"Id\", \"it's\"⏎FROM \"Orders\" WHERE n = 'zqsent'", "SELECT \"Id\", \"it's\"" },
        { MySQL, "UPDATE \"Orders\" SET \"Paid\" = 1 WHERE \"n\" LIKE 'zqsent'", "UPDATE \"Orders\" SET \"Paid\" = {n} WHERE \"n\" LIKE '{s}'" },
        { MySQL, "INSERT INTO \"Orders\" (\"n\") SELECT 'zqsent'", "INSERT INTO \"Orders\" (\"n\") SELECT '{s}'" },
        { MySQL, "SELECT \"n\" FROM t JOIN \"Lines\" ON 1 = 1", "SELECT \"n\" FROM t JOIN \"Lines\" ON {n} = {n}" },
        { MySQL, "TRUNCATE TABLE \"Orders\"", "TRUNCATE TABLE \"Orders\"" },
        { MySQL, "SELECT EXTRACT(YEAR FROM \"2026-01-01\"), \"zqsent\" x FROM t", "SELECT EXTRACT(YEAR FROM \"{v}\"), \"{v}\" x FROM t" },
        { MySQL, "UPDATE t SET a = 'x FROM \"y\"', b = \"FROM \\\"zq\" WHERE c = \"zqsent\"", "UPDATE t SET a = '{s}', b = \"{v}\" WHERE c = \"{v}\"" },
        // ── Oracle: q'[ ]' with whatever bracket ──
        { Oracle, "INSERT INTO t VALUES (q'[it's zqsent⏎more]', 1)", "INSERT INTO t VALUES (q'{s}', {n})" },
        { Oracle, "INSERT INTO t VALUES (nq'!it's zqsent!', 1)", "INSERT INTO t VALUES (nq'{s}', {n})" },
        { Oracle, "BEGIN p('zqsent⏎more'); END;", "BEGIN p('{s}'); END;" },
        { Oracle, "SELECT * FROM \"T\" WHERE \"A\" = \"B\" AND n > 1.5E0d AND m IN (2.5f, 'zqsent', 'zq')", "SELECT * FROM \"T\" WHERE \"A\" = \"B\" AND n > {n} AND m IN ({n}, '{s}')" },
        { Oracle, "/* a /* b */ SELECT 'zqsent' FROM dual", "/* a /* b */ SELECT '{s}' FROM dual" },
        // ── SQLite: a double-quoted string is a name, but in VALUES ──
        { SQLite, "INSERT INTO t (\"a\") VALUES (\"zqsent\", 'zqsent⏎more')", "INSERT INTO t (\"a\") VALUES (\"{v}\", '{s}')" },
        { SQLite, "INSERT INTO t (\"a\") VALUES (\"zqsent\"), (\"zqsent\") ON CONFLICT (\"a\") DO UPDATE SET \"b\" = 1", "INSERT INTO t (\"a\") VALUES (\"{v}\"), (\"{v}\") ON CONFLICT (\"a\") DO UPDATE SET \"b\" = {n}" },
        { SQLite, "SELECT 1 FROM (VALUES (\"zqsent\")) v WHERE a IN (\"zqsent\") GROUP BY y, (\"b\")", "SELECT {n} FROM (VALUES (\"{v}\")) v WHERE a IN (\"{v}\") GROUP BY y, (\"b\")" },
        { SQLite, "SELECT [it's], `it's` FROM t WHERE n = 'zqsent'", "SELECT [it's], `it's` FROM t WHERE n = '{s}'" },
        { SQLite, "VALUES (\"zqsent\") ORDER BY a, (\"b\")", "VALUES (\"{v}\") ORDER BY a, (\"b\")" },
        // ── Spanner and BigQuery: both quotes, tripled too, over lines ──
        { Spanner, "INSERT INTO t (a, b) VALUES (\"\"\"it's \"zqsent\"⏎more\"\"\", 1)", "INSERT INTO t (a, b) VALUES (\"{v}\", {n})" },
        { Spanner, "INSERT INTO t (a, b) VALUES ('''it's zqsent⏎more''', 1)", "INSERT INTO t (a, b) VALUES ('{s}', {n})" },
        // Its PostgreSQL dialect.
        { Spanner, "SELECT \"Id\", \"Name\" FROM \"Singers\" WHERE \"Id\" = $1 AND n = 'it''s zqsent\\' AND m = 1", "SELECT \"Id\", \"Name\" FROM \"Singers\" WHERE \"Id\" = ${n} AND n = '{s}' AND m = {n}" },
        { BigQuery, "SELECT * FROM `ds.t` WHERE STARTS_WITH(n, \"zqsent\") AND n IN UNNEST([\"zqsent\", 'zqsent'])", "SELECT * FROM `ds.t` WHERE STARTS_WITH(n, \"{v}\") AND n IN UNNEST([\"{v}\", '{s}'])" },
        { BigQuery, "# the customer's orders⏎SELECT 'zqsent'", "# the customer's orders" },
        { BigQuery, "{\"query\":\"INSERT INTO ds.t (a) VALUES (\\\"zqsent\\\")\",\"useLegacySql\":false}", "INSERT INTO ds.t (a) VALUES (\"{v}\")" },
        // ── ClickHouse: a backslash escapes, brackets are arrays, and data may follow FORMAT ──
        { ClickHouse, "INSERT INTO t VALUES (['it\\'s zqsent⏎more'], 1)", "INSERT INTO t VALUES (['{s}'], {n})" },
        { ClickHouse, "INSERT INTO t FORMAT JSONEachRow {\"name\":\"zqsent\",\"n\":1}", "INSERT INTO t FORMAT JSONEachRow {\"name\":\"{v}\",\"n\":{n}}" },
        { ClickHouse, "INSERT INTO t FORMAT CSV zqsent,1", "INSERT INTO t FORMAT CSV {v}" },
        { ClickHouse, "INSERT INTO t FORMAT Values ('zqsent', 1)", "INSERT INTO t FORMAT Values ('{s}', {n})" },
        { ClickHouse, "SELECT 1 FORMAT JSON SETTINGS a = 'zqsent'", "SELECT {n} FORMAT JSON SETTINGS a = '{s}'" },
        { ClickHouse, "INSERT INTO t VALUES ($$zqsent$$, $a$zq$$sent$a$)", "INSERT INTO t VALUES ('{s}', '{s}')" },
        { ClickHouse, "SELECT 1 # the owner's⏎FROM t WHERE n = 'zqsent'", "SELECT {n} # the owner's" },
        { ClickHouse, "#! the owner's⏎SELECT 'zqsent'", "#! the owner's" },
        { ClickHouse, "SELECT 1 #x, 'zqsent'", "SELECT {n} #x, '{s}'" },
        { ClickHouse, "SHOW TABLES FORMAT JSON SETTINGS a = 'zqsent'", "SHOW TABLES FORMAT JSON SETTINGS a = '{s}'" },
        { ClickHouse, "/* a /* b */ it's */ SELECT 'zqsent'", "/* a /* b */ it's */ SELECT '{s}'" },
        { ClickHouse, "INSERT INTO t SELECT format AS f, \"g\" FROM u WHERE a = \"b\" AND c = 'zqsent'", "INSERT INTO t SELECT format AS f, \"g\" FROM u WHERE a = \"b\" AND c = '{s}'" },
        { ClickHouse, "INSERT INTO Format (a) VALUES ('zqsent')", "INSERT INTO Format (a) VALUES ('{s}')" },
        { ClickHouse, "INSERT INTO t VALUES ({'zqsent': 1}, ['zq', 'zqsent'], [1, -2])", "INSERT INTO t VALUES ({'{s}': {n}}, ['{s}'], [{n}])" },
        // ── Cosmos DB: both quotes are values with backslash escapes, and a string in brackets is a property ──
        { CosmosDB, "SELECT VALUE root FROM root WHERE STARTSWITH(root[\"it's\"], \"zqsent\")", "SELECT VALUE root FROM root WHERE STARTSWITH(root[\"it's\"], \"{v}\")" },
        { CosmosDB, "SELECT * FROM c WHERE c.n IN (\"zqsent\", 'zq\\'sent⏎more') AND c.m = 1", "SELECT * FROM c WHERE c.n IN (\"{v}\", '{s}') AND c.m = {n}" },
        { CosmosDB, "SELECT * FROM c WHERE ARRAY_CONTAINS([\"zqsent\", 'zqsent'], c['it'][\"n\"])", "SELECT * FROM c WHERE ARRAY_CONTAINS([\"{v}\", '{s}'], c['it'][\"n\"])" },
        { CosmosDB, "{\"query\":\"SELECT * FROM c WHERE CONTAINS(c.n, \\\"zqsent\\nmore\\\") AND c.m = 1\",\"parameters\":[]}", "SELECT * FROM c WHERE CONTAINS(c.n, \"{v}\") AND c.m = {n}" },
        // The fields of what a query makes are names, and its LINQ provider writes every value into the statement.
        { CosmosDB, "SELECT VALUE {\"Name\": root[\"Name\"], 'To': root[\"To\"]} FROM root WHERE ({\"To\" : 1}[\"To\"] = \"zqsent\")", "SELECT VALUE {\"Name\": root[\"Name\"], 'To': root[\"To\"]} FROM root WHERE ({\"To\" : {n}}[\"To\"] = \"{v}\")" },
        { CosmosDB, "SELECT VALUE (c.on ? \"zqsent\" : \"zq\") FROM c WHERE c.a = true AND c.b > -0.5 AND c.d IN (\"zq\", \"zqsent\")", "SELECT VALUE (c.on ? \"{v}\" : \"{v}\") FROM c WHERE c.a = {b} AND c.b > {n} AND c.d IN (\"{v}\")" },
        { CosmosDB, "SELECT VALUE {\"k\": \"zqsent\", \"on\": true, \"v\": [1, -2, 3.5]} FROM c WHERE true AND false AND c.true", "SELECT VALUE {\"k\": \"{v}\", \"on\": {b}, \"v\": [{n}]} FROM c WHERE true AND {b} AND c.true" },
        { CosmosDB, "SELECT VALUE -5 FROM c WHERE c.value -5 > 0", "SELECT VALUE {n} FROM c WHERE c.value -{n} > {n}" },
        { CosmosDB, "SELECT * FROM c WHERE f([1,2], 3, [\"zq\"], \"zqsent\") AND c.n IN (f([1]), 2, null, null, true, false)", "SELECT * FROM c WHERE f([{n}], {n}, [\"{v}\"], \"{v}\") AND c.n IN (f([{n}]), {n}, null, {b})" },
        // ── Elasticsearch: ES|QL has values in double quotes, its SQL names ──
        { Elasticsearch, "FROM t | WHERE MATCH(n, \"zqsent\") AND n RLIKE \"\"\"zq\"sent\"\"\"", "FROM t | WHERE MATCH(n, \"{v}\") AND n RLIKE \"{v}\"" },
        { Elasticsearch, "FROM t | WHERE `it's` == \"zq\\\"sent\" AND m == 1", "FROM t | WHERE `it's` == \"{v}\" AND m == {n}" },
        { Elasticsearch, "FROM \"orders-*\", t | WHERE MATCH(n, \"zqsent\", {\"operator\": \"AND\"}) AND m IN (\"zqsent\"::keyword, \"zq\"::keyword)", "FROM \"orders-*\", t | WHERE MATCH(n, \"{v}\", {\"operator\": \"{v}\"}) AND m IN (\"{v}\"::keyword, \"{v}\"::keyword)" },
        { Elasticsearch, "{\"query\":\"SELECT \\\"it's\\\" FROM t WHERE n = 'zqsent'\"}", "SELECT \"it's\" FROM t WHERE n = '{s}'" },
        // ── A category that does not name its dialect: what no dialect reads otherwise ──
        { Database, "SELECT * FROM [Owner's Table] WHERE n = 'zqsent'", "SELECT * FROM [Owner's Table] WHERE n = '{s}'" },
        { Database, "SELECT \"it's\", [it's] FROM t WHERE n = 'it\\'s zqsent⏎more' AND m = 1", "SELECT \"it's\", [it's] FROM t WHERE n = '{s}' AND m = {n}" },
        { Database, "SELECT `it's`, `a``'b` FROM t WHERE n = 'it\\'s zqsent⏎more' AND m = 1", "SELECT `it's`, `a``'b` FROM t WHERE n = '{s}' AND m = {n}" },
        { SQL, "INSERT INTO \"t\" (\"a\") VALUES (\"zqsent\", 'c:\\', 'zqsent')", "INSERT INTO \"t\" (\"a\") VALUES (\"{v}\", '{s}', '{s}')" },
        { SQL, "SELECT ARRAY[lower('zqsent'), 'zqsent'], x['zqsent'] FROM t", "SELECT ARRAY[lower('{s}'), '{s}'], x['{s}'] FROM t" },
        { SQL, "SELECT * FROM t WHERE n LIKE 'zqsent\\_x' ESCAPE '\\' AND m = 'zqsent'", "SELECT * FROM t WHERE n LIKE '{s}' ESCAPE '{s}' AND m = '{s}'" },
        { SQL, "MERGE INTO t USING (VALUES (\"zqsent\", 1), (\"zqsent\", 2)) AS s (\"a\", \"b\") ON 1 = 1", "MERGE INTO t USING (VALUES (\"{v}\", {n}), (\"{v}\", {n})) AS s (\"a\", \"b\") ON {n} = {n}" },
        { SQL, "SELECT * FROM \"o\" WHERE \"o\".\"a\" = \"o\".\"b\" AND n IN (\"zqsent\", \"zqsent\")", "SELECT * FROM \"o\" WHERE \"o\".\"a\" = \"o\".\"b\" AND n IN (\"{v}\")" },
        { SQL, "SELECT * FROM t WHERE n = ANY(ARRAY['5\" pipe', 'zqsent'])", "SELECT * FROM t WHERE n = ANY(ARRAY['{s}'])" },
        { SQL, "SELECT * FROM t WHERE n = ANY(ARRAY['a--b', 'zqsent'])", "SELECT * FROM t WHERE n = ANY(ARRAY['{s}'])" },
        { SQL, "SELECT * FROM t WHERE n = ANY(ARRAY['a/*b', 'zqsent'])", "SELECT * FROM t WHERE n = ANY(ARRAY['{s}'])" },
        { SQL, "SELECT * FROM t WHERE n = ANY(ARRAY[E'it\\'s', 'zqsent', 1])", "SELECT * FROM t WHERE n = ANY(ARRAY[E'{s}', {n}])" },
        { SQL, "SELECT * FROM t WHERE n = ANY(ARRAY['a[1]', 'zqsent'])", "SELECT * FROM t WHERE n = ANY(ARRAY['{s}'])" },
        { SQL, "SELECT ['5\" zqsent'], [x, 'a\"b', 'zqsent'], [N'it''s \"', 'zqsent'] FROM t", "SELECT ['{s}'], [x, '{s}'], [N'{s}'] FROM t" },
        { SQL, "SELECT [Owner's Name], [Owner's and Driver's], [a--b], [a/*b], [5\" Pipe], [the 'big' one] FROM t WHERE n = 'zqsent'", "SELECT [Owner's Name], [Owner's and Driver's], [a--b], [a/*b], [{n}\" Pipe], [the '{s}' one] FROM t WHERE n = '{s}'" },
        { SQL, "SELECT [DATE'2026-01-01', 'zqsent'], [x'41', 'zqsent'] FROM t", "SELECT [DATE'{s}', '{s}'], [x'{s}'] FROM t" },
        // A backslash escapes or it does not, in all of a statement: the reading holds in which every string ends and none runs into a word.
        { SQL, "INSERT INTO t VALUES ('\\'@zqsent', '\\'\\'zqsent', 'zq\\'')", "INSERT INTO t VALUES ('{s}', '{s}', '{s}')" },
        { SQL, "INSERT INTO t VALUES ('c:\\', 'zqsent\\'||'zqsent', _utf8'zq')", "INSERT INTO t VALUES ('{s}', '{s}'||'{s}', _utf8'{s}')" },
        { SQL, "INSERT INTO t VALUES ('c:\\', 'zqsent", "INSERT INTO t VALUES ('{s}', '{s}'" },
        { SQL, "INSERT INTO t VALUES ('it\\'s zqsent', 'zq", "INSERT INTO t VALUES ('{s}', '{s}'" },
        { SQL, "INSERT INTO t VALUES ('\\'; /* zqsent')", "INSERT INTO t VALUES ('{s}')" },
        { SQL, "SELECT * FROM users WHERE name = '\\' OR 1=1 --zqsent'", "SELECT * FROM users WHERE name = '{s}'" },
        { SQL, "INSERT INTO t VALUES ('\\'', 5)", "INSERT INTO t VALUES ('{s}', {n})" },
        { SQL, "INSERT INTO t VALUES ('the boys\\' zqsent', 5, ' zq", "INSERT INTO t VALUES ('{s}', {n}, '{s}'" },
        { SQL, "INSERT INTO t VALUES (_utf8'it\\'s zqsent', 5)", "INSERT INTO t VALUES (_utf8'{s}', {n})" },
        // PostgreSQL's, where it escapes in the strings that say so and in no other.
        { SQL, "INSERT INTO t VALUES (E'it\\'s zqsent', 'c:\\', 'zqsent')", "INSERT INTO t VALUES (E'{s}', '{s}', '{s}')" },
        { SQL, "INSERT INTO t VALUES ( 'zq\\' , ' , ' zqsent\\' , ' , 5)", "INSERT INTO t VALUES ( '{s}' , '{s}' , {n})" },
        { SQL, "INSERT INTO `t` VALUES ('c:\\', 'zqsent')", "INSERT INTO `t` VALUES ('{s}', '{s}')" },
        // A name in backticks, and double quotes hold values and a backslash escapes: MySQL.
        { SQL, "SELECT * FROM `t` WHERE f(n, \"zqsent\") = 'the boys\\' zqsent' # the owner's", "SELECT * FROM `t` WHERE f(n, \"{v}\") = '{s}' # the owner's" },
        { SQL, "SELECT `a` FROM \"t\" WHERE \"b\" > 1 AND n = 'x `y`'", "SELECT `a` FROM \"t\" WHERE \"b\" > {n} AND n = '{s}'" },
        { SQL, "SELECT \"a\", \"b\" FROM t WHERE n = 'x `y` zqsent'", "SELECT \"a\", \"b\" FROM t WHERE n = '{s}'" },
        { SQL, "SELECT * FROM t WHERE a IN (SELECT b FROM u WHERE c IN (\"zq\", \"zqsent\"))", "SELECT * FROM t WHERE a IN (SELECT b FROM u WHERE c IN (\"{v}\"))" },
        // Cypher, through a span: what stands behind a colon in braces is no column.
        { Database, "MATCH (n:Person {name: \"zqsent\", age: 5}) RETURN n", "MATCH (n:Person {name: \"{v}\", age: {n}}) RETURN n" },
        { SQL, "CALL save(\"zqsent\", 1)", "CALL save(\"{v}\", {n})" },
        { SQL, "INSERT INTO t VALUES ('the boys\\' zqsent', 1)", "INSERT INTO t VALUES ('{s}', {n})" },
        { SQL, "INSERT INTO t VALUES (q'[it's zqsent]', nQ'!it's zq!', 1)", "INSERT INTO t VALUES (q'{s}', nQ'{s}', {n})" },
        { SQL, "SELECT * FROM t WHERE a = 1 /*action='it\\'s zqsent',x=\"zq\"*/", "SELECT * FROM t WHERE a = {n} /*action='{s}',x=\"{v}\"*/" },
        { SQL, "INSERT INTO Value (\"Data\", \"Kind\") VALUES (\"zqsent\", @p1)", "INSERT INTO Value (\"Data\", \"Kind\") VALUES (\"{v}\", @p1)" },
        { SQL, "INSERT INTO t (a) VALUE (\"zqsent\")", "INSERT INTO t (a) VALUE (\"{v}\")" },
        { SQL, "DELETE FROM t WHERE a IN (12345678901234567, 5) AND b IN (7f1f3a34-6a1d-4a6c-9d5a-0c6f9f0a1b2c, 5, 5x, x5)", "DELETE FROM t WHERE a IN ({id}, {n}) AND b IN ({id}, {n}, 5x, x5)" },
        { Database, "INSERT INTO t VALUES ($$it's zqsent$$, 1)", "INSERT INTO t VALUES ('{s}', {n})" },
        { Database, "/* a /* b */ it's */ SELECT 'zqsent'", "/* a /* b */ it's */ SELECT '{s}'" },
        // ── What the statement is: past a prologue of SET, and past the line breaks in front of it ──
        { SqlServer, "SET @a = 'first; zqsent'; SET NOCOUNT ON;⏎INSERT INTO T VALUES (1)", "INSERT INTO T VALUES ({n})" },
        { SqlServer, "SET CONTEXT_INFO @who;⏎-- Parameters: @who=zqsent", "SET CONTEXT_INFO @who;" },
        { SqlServer, "SET @a = 'first; zqsent';", "SET @a = '{s}';" },
        { SqlServer, "⏎    SELECT Id⏎    FROM T", "SELECT Id" },
        { SqlServer, "SET @a = 'zqsent⏎more'", "SET @a = '{s}'" },
        // A SET needs no semicolon behind it: it ends where a word opens a statement, which none does behind an operator or in brackets.
        { SqlServer, "SET NOCOUNT ON⏎INSERT INTO A VALUES (1);⏎SELECT SCOPE_IDENTITY();", "INSERT INTO A VALUES ({n});" },
        { SqlServer, "SET NOCOUNT ON⏎⏎  SET XACT_ABORT ON DELETE FROM T WHERE n = 'a;zqsent'", "DELETE FROM T WHERE n = '{s}'" },
        { SqlServer, "SET @a = (⏎SELECT MAX(Id) FROM T);⏎SELECT 1", "SELECT {n}" },
        { SqlServer, "SET @a =⏎REPLACE(@b, 'x', 'zqsent') +⏎REPLACE(@b, 'y', 'zqsent');⏎SELECT 1", "SELECT {n}" },
        { SqlServer, "SET NOCOUNT ON⏎-- Parameters: @who=zqsent", "SET NOCOUNT ON" },
        { SqlServer, "SET IDENTITY_INSERT [Owner's] ON INSERT INTO [Owner's] VALUES (1) SET IDENTITY_INSERT [Owner's] OFF", "INSERT INTO [Owner's] VALUES ({n}) SET IDENTITY_INSERT [Owner's] OFF" },
        { SqlServer, "SET @a = CASE WHEN @b = 'zqsent' THEN 1 ELSE 2 END -- it's⏎IF @a = 1 SELECT 'zqsent'", "IF @a = {n} SELECT '{s}'" },
        { MySQL, "SET CHARACTER SET utf8mb4", "SET CHARACTER SET utf8mb4" },
        { MySQL, "SET CHARACTER SET 'zqsent'; SELECT 1", "SELECT {n}" },
        // ── A value no quote closes: a statement cut where it was captured ──
        { SqlServer, "INSERT INTO T VALUES ('zqsent zqsent", "INSERT INTO T VALUES ('{s}'" },
        { SqlServer, "INSERT INTO T VALUES ('zqsent zqs⏎… [truncated 912 characters]", "INSERT INTO T VALUES ('{s}'" },
        // ── Documents ──
        { MongoDB, "{ \"find\" : \"users\", \"filter\" : { \"name\" : \"zqsent⏎more\", \"age\" : 5 } }", "{ \"find\" : \"{v}\", \"filter\" : { \"name\" : \"{v}\", \"age\" : {n} } }" },
        // A shell's fields have no quotes, and there a sign says no more than elsewhere.
        { MongoDB, "{ a: -5, b: 1.5, c: [-1, 2], d: [0xAF, 5, 0xAF], e: { $gt: -7 }, f: 2026-12-29 }", "{ a: {n}, b: {n}, c: [{n}], d: [0xAF, {n}, 0xAF], e: { $gt: {n} }, f: {ts} }" },
        { MongoDB, "{ find: 'zqsent', 'it': \"zqsent\", 'a b' : { $in: ['zq\\'sent', 'zqsent⏎'] }, n: 1 }", "{ find: '{s}', 'it': \"{v}\", 'a b' : { $in: ['{s}'] }, n: {n} }" },
        { MongoDB, "{ \"$and\" : [{ \"$gt\" : 5.5 }, { \"$lt\" : 6 }] }", "{ \"$and\" : [{ \"$gt\" : {n} }, { \"$lt\" : {n} }] }" },
        // MongoDB's ids, dates and numbers in a list are one of a kind each, as plain ones are.
        { MongoDB, "{ \"_id\" : { \"$in\" : [{ \"$oid\" : \"5f01\" }, { \"$oid\" : \"5f02⏎\" }, { \"$date\" : { \"$numberLong\" : \"5\" } }, { \"$date\" : { \"$numberLong\" : \"6\" } }, { \"a\" : 1 }, { \"a\" : 2 }] } }",
            "{ \"_id\" : { \"$in\" : [{ \"$oid\" : \"{v}\" }, { \"$date\" : { \"$numberLong\" : \"{v}\" } }, { \"a\" : {n} }, { \"a\" : {n} }] } }" },
        { DynamoDB, "{\"Statement\":\"SELECT * FROM t WHERE n = 'zqsent'\",\"Limit\":1.5}", "{\"Statement\":\"{v}\",\"Limit\":{n}}" },
        { CosmosDB, "{\"id\":\"1\",\"query\":\"select what zqsent owes\",\"at\":-1.5e-7}", "{\"id\":\"{v}\",\"query\":\"{v}\",\"at\":{n}}" },
        { CosmosDB, "{\"query\":\"what zqsent owes\",\"id\":\"1\"}", "{\"query\":\"{v}\",\"id\":\"{v}\"}" },
        { Elasticsearch, "{\"query\":\"zqsent shoes\",\"user\":5}", "{\"query\":\"{v}\",\"user\":{n}}" },
        // A number of sixteen digits is an id to the patterns, here as where nothing of the document is read otherwise.
        { CosmosDB, "{\"ids\":[1,12345678901234567,-12345678901234567,2],\"n\":-5,\"m\":1.5}", "{\"ids\":[{n},{id},-{id},{n}],\"n\":{n},\"m\":{n}}" },
        { CosmosDB, "{\"id\":\"1\",\"tags\":[\"a\",\"b\",\"c\"],\"at\":[1, 2.5, -3e9],\"on\":[true,false],\"zqsent", "{\"id\":\"{v}\",\"tags\":[\"{v}\"],\"at\":[{n}],\"on\":[{b}],\"{v}\"" },
        // ── Redis: the content is the value itself, and a hash's fields are its shape ──
        { Redis, "zqsent plain text", "{v}" },
        { Redis, "\"zqsent\"", "{v}" },
        { Redis, "<a>zqsent</a>", "{v}" },
        { Redis, "{\"name\":\"zqsent⏎more\",\"n\":1}", "{\"name\":\"{v}\",\"n\":{n}}" },
        { Redis, "42", "{n}" },
        { Redis, "42⏎zqsent", "{v}" },
        { Redis, "7f1f3a34-6a1d-4a6c-9d5a-0c6f9f0a1b2c", "{id}" },
        // A number however it is written, and a document only where the text is one to its end or to where it was cut.
        { Redis, "19.99", "{n}" },
        { Redis, "-5", "{n}" },
        { Redis, "1E+20", "{n}" },
        { Redis, "NaN", "{v}" },
        { Redis, "[2026-12-29 10:00:00] zqsent logged in", "{v}" },
        { Redis, "[1] zqsent", "{v}" },
        { Redis, "{\"a\":1} zqsent", "{v}" },
        { Redis, "{\"a\":\"zqsent\",\"b\":\"zq⏎⏎…truncated (9000 chars total)", "{\"a\":\"{v}\",\"b\":\"{v}\"" },
        { Redis, "[\"zqsent\",\"zq …[bulk string truncated: 9000 bytes]", "[\"{v}\"" },
        { Redis, "{\"a\":\"zqsent\",\"b\":12⏎⏎…truncated (9000 chars total)", "{\"a\":\"{v}\",\"b\":{n}" },
        { Redis, "{\"a\":\"b\",\"c\":12 …[bulk string truncated: 9000 bytes]", "{\"a\":\"{v}\",\"c\":{n}" },
        // What somebody saved in it is no statement.
        { Redis, "{\"query\":\"show me zqsent\"}", "{\"query\":\"{v}\"}" },
    };

    [Theory]
    [MemberData(nameof(Statements))]
    public void A_statement_is_read_without_what_was_sent(string category, string statement, string said)
    {
        var head = Head(statement.Replace("⏎", "\n", StringComparison.Ordinal), category);

        Assert.Equal(said, head);
        // Whichever way the lines end.
        Assert.Equal(said, Head(statement.Replace("⏎", "\r\n", StringComparison.Ordinal), category));
    }

    [Theory]
    [InlineData("HashSet", "email=zqsent, address=12, zqsent Street = 5, name=zqsent", "email={v}, address={v}, name={v}")]
    [InlineData("HSET", "doc={\"name\":\"zqsent\"}", "doc={v}")]
    [InlineData("Set", "eyJzcXNlbnQiOjF9zqsent==", "{v}")]
    public void A_hash_is_its_fields_and_any_other_value_is_one(string method, string content, string said) => Assert.Equal(said, Head(content, Redis, method: method));

    [Theory]
    [InlineData(MongoDB, "Find shop.users filter={ \"email\" : \"zqsent\" }", "Find shop.users")]
    [InlineData(SqlServer, "EXEC dbo.SaveNote\t'zqsent'", "EXEC dbo.SaveNote")]
    [InlineData(SqlServer, "EXEC dbo.SaveNote\n'zqsent',", "EXEC dbo.SaveNote")]
    [InlineData(Bigtable, "ReadRows table=t row=zqsent", "ReadRows table=t")]
    [InlineData(Elasticsearch, "IndexDocument /orders/zqsent", "IndexDocument /orders")]
    [InlineData(Elasticsearch, "Search /orders", "Search /orders")]
    [InlineData(MongoDB, "Insert (×3) → orders", "Insert → orders")]
    [InlineData(Elasticsearch, "Index → logs-2026-12-29", "Index → logs-{ts}")]
    [InlineData(Elasticsearch, "Index → test-7f1f3a34-6a1d-4a6c-9d5a-0c6f9f0a1b2c", "Index → test-{id}")]
    [InlineData(SqlServer, "SELECT FROM Orders2", "SELECT FROM Orders2")]
    [InlineData(SQL, "GET /orders/open", "GET /orders/open")]
    [InlineData(MongoDB, "Find ← users", "Find ← users")]
    [InlineData(SqlServer, "SELECT FROM Orders", "SELECT FROM Orders")]
    [InlineData(HTTP, "Click \"it\"", "Click \"it\"")]
    public void A_label_is_the_operation_and_what_it_is_done_to(string category, string method, string said)
    {
        var line = InteractionShape.Calls(Call("{}", category, method)).Single();
        Assert.Equal(said, line.Method);
        Assert.Equal(method, InteractionShape.Calls(Call("{}", category, method), null, 12).Single().Method);
    }

    [Theory]
    [InlineData(Elasticsearch, "Index → searches", "{\"user\":5,\"query\":\"show me zqsent shoes\"}", "{\"user\":{n},\"query\":\"{v}\"}")]
    [InlineData(Elasticsearch, "IndexDocument /prompts/5", "{\"query\":\"explain the zqsent contract to me\"}", "{\"query\":\"{v}\"}")]
    [InlineData(Elasticsearch, "Update searches", "{\"query\":\"from zqsent to paris\"}", "{\"query\":\"{v}\"}")]
    // The client's CreateAsync has no label of its own.
    [InlineData(Elasticsearch, "Other", "{\"query\":\"from zqsent to paris\",\"at\":1}", "{\"query\":\"{v}\",\"at\":{n}}")]
    [InlineData(Elasticsearch, "Other", "{\"columnar\":true,\"query\":\"FROM orders | WHERE n == \\\"zqsent\\\"\",\"params\":[1]}", "FROM orders | WHERE n == \"{v}\"")]
    [InlineData(Elasticsearch, "Other", "{\"query\":\"zqsent shoes\"}", "{\"query\":\"{v}\"}")]
    [InlineData(Elasticsearch, "Other", "{\"query\":\"TS metrics | WHERE a == \\\"zqsent\\\"\"}", "TS metrics | WHERE a == \"{v}\"")]
    [InlineData(Elasticsearch, "Other", "{\"size\":5,\"query\":\"process where process.name like~ (\\\"zq*\\\", \\\"zqsent\\\")\"}", "process where process.name like~ (\"{v}\", \"{v}\")")]
    [InlineData(MongoDB, "Insert", "{\"query\":\"with zqsent\"}", "{\"query\":\"{v}\"}")]
    [InlineData(DynamoDB, "PutItem", "{\"query\":\"with zqsent\"}", "{\"query\":\"{v}\"}")]
    [InlineData(CosmosDB, "Create", "{\"query\":\"the place where zqsent lives\"}", "{\"query\":\"{v}\"}")]
    [InlineData(BigQuery, "Query", "{\"useLegacySql\":false,\"query\":\"SELECT 'zqsent'\"}", "SELECT '{s}'")]
    [InlineData(Database, "POST", "{\"query\":\"SELECT 'zqsent'\",\"db\":\"x\"}", "SELECT '{s}'")]
    public void What_somebody_stored_or_searched_for_is_no_statement(string category, string method, string content, string said) => Assert.Equal(said, Head(content, category, method: method));

    /// <summary>A run reads each content once, and under each label it was sent with where that says how it is read.</summary>
    [Theory]
    [InlineData(Redis, "email=zqsent", "HashSet", "email={v}", "Set", "{v}")]
    [InlineData(Elasticsearch, "{\"query\":\"SELECT 'zqsent'\"}", "Other", "SELECT '{s}'", "Index → searches", "{\"query\":\"{v}\"}")]
    public void One_content_under_two_labels_is_read_by_each(string category, string content, string one, string said, string other, string saidThere)
    {
        var heads = new StatementHeads();
        var calls = InteractionShape.Calls(InteractionShape.RawCalls([.. Call(content, category, one), .. Call(content, category, other), .. Call(content, category, one)], heads), null, InteractionShape.Version, heads);
        Assert.Equal([said, saidThere, said], calls.Select(c => c.Uri["/Orders ".Length..]));
    }

    /// <summary>Statements in which no rule before 13 went wrong, read as they were: the move costs them nothing.</summary>
    [Theory]
    [InlineData(SqlServer, "SELECT [o].[Id], [o].[Total] FROM [Orders] AS [o] WHERE [o].[Name] = N'x' AND [o].[Id] = @p0\nORDER BY [o].[Id]")]
    [InlineData(SqlServer, "SET NOCOUNT ON;\r\nINSERT INTO [Orders] ([Total])\r\nVALUES (@p0);")]
    [InlineData(PostgreSQL, "SELECT o.\"Id\" FROM \"Orders\" AS o WHERE o.\"Name\" = 'it''s' AND o.\"a\" = \"b\".\"c\"")]
    [InlineData(PostgreSQL, "-- the 5 newest orders\n\nSELECT 1")]
    [InlineData(PostgreSQL, "SELECT * FROM t WHERE a = true AND b IN (true, false)")]
    [InlineData(MySQL, "SELECT * FROM t WHERE n = \"x\" AND m LIKE \"y%\"")]
    [InlineData(MySQL, "SELECT 1 AS \"Value\"")]
    [InlineData(CosmosDB, "{\"query\":\"SELECT VALUE root FROM root WHERE (root[\\\"name\\\"] = \\\"x\\\")\"}")]
    [InlineData(CosmosDB, "SELECT VALUE {\"Name\": root[\"Name\"], \"Total\": root[\"Total\"]} FROM root")]
    [InlineData(CosmosDB, "SELECT VALUE {\"To\": root[\"To\"]} FROM root WHERE ({\"To\": root[\"To\"]}[\"To\"][\"City\"] = @p)")]
    [InlineData(CosmosDB, "SELECT c._rid, [{\"item\": c[\"Total\"]}] AS orderByItems, c AS payload FROM c ORDER BY c[\"Total\"]")]
    [InlineData(CosmosDB, "SELECT VALUE [{\"item\": COUNT(1)}] FROM c")]
    [InlineData(PostgreSQL, "SELECT * FROM t WHERE (a, b) IN (SELECT \"A\", \"B\" FROM u)")]
    [InlineData(SQL, "SELECT * FROM t WHERE a IN (SELECT \"Id\" FROM \"Orders\", \"Lines\")")]
    [InlineData(SQL, "SELECT * FROM t WHERE a IN (WITH x AS (SELECT 1) SELECT \"Id\", \"No\" FROM x)")]
    [InlineData(SQL, "INSERT INTO Value (\"Data\", \"Kind\") VALUES (@p0, @p1)")]
    [InlineData(SQL, "SELECT * FROM \"Prices\" WHERE @on BETWEEN \"From\" AND \"To\"")]
    [InlineData(SQLite, "SELECT [Total] -5 FROM [Orders] WHERE [Qty]-1 > 0")]
    [InlineData(SQL, "INSERT INTO dbo.Value (\"Data\", \"Kind\") VALUES (@p0, @p1)")]
    [InlineData(ClickHouse, "INSERT INTO t SELECT format AS f, g FROM u")]
    [InlineData(Spanner, "SELECT \"Id\", \"Name\" FROM \"Singers\" WHERE \"Id\" = $1")]
    [InlineData(PostgreSQL, "SELECT 1 /*traceparent='00-5bd6-01',tracestate='x'*/")]
    [InlineData(SqlServer, "SELECT [o].[Id], [o].[CustomerName], [o].[DeliveryAddress], [o].[InvoiceAddress], [o].[Notes], [o].[Reference], [o].[Total] * 1.5 FROM [Orders] AS [o]")]
    [InlineData(SQL, "SELECT ARRAY['a'], x[1]['b'] FROM t WHERE id IN (@id) AND n IN ('a') AND m IN (SELECT 1)")]
    [InlineData(CosmosDB, "{\"id\":\"1\",\"total\":5,\"tags\":[\"a\",\"b\"],\"at\":[1,\"a\",null,true]}")]
    [InlineData(Redis, "{\"name\":\"x\"}")]
    [InlineData(MongoDB, "{ \"find\" : \"users\", \"filter\" : { \"n\" : -5, \"ok\" : true } }")]
    public void What_was_read_right_is_read_as_it_was(string category, string statement)
    {
        Assert.Equal(Head(statement, category, 12), Head(statement, category));
        Assert.Null(InteractionShape.RawCalls(Call(statement, category)).Single().Head13);
    }

    // ─── A value is one, whatever it says and however long it is ───

    [Theory]
    [InlineData(SqlServer, "INSERT INTO T (Body, Kind) VALUES ('§', 1)", "INSERT INTO T (Body, Kind) VALUES ('{s}', {n})")]
    [InlineData(MySQL, "INSERT INTO T (Body, Kind) VALUES (\"§\", 1)", "INSERT INTO T (Body, Kind) VALUES (\"{v}\", {n})")]
    [InlineData(CosmosDB, "{\"id\":\"1\",\"text\":\"§\",\"mode\":2}", "{\"id\":\"{v}\",\"text\":\"{v}\",\"mode\":{n}}")]
    public void A_statement_is_one_call_whatever_the_length_and_the_lines_of_its_value(string category, string statement, string said)
    {
        // Around 2,000 characters above all, where the head was cut: in the value, at a quote in it, and right behind it.
        var at = statement.IndexOf('§', StringComparison.Ordinal);
        foreach (var length in new[] { 0, 1, 100, 1900, 5000 }.Concat(Enumerable.Range(1985 - at, 30)))
            Assert.Equal(said, Head(statement.Replace("§", new string('x', length), StringComparison.Ordinal), category));
        Assert.Equal(said, Head(statement.Replace("§", "two\nlines", StringComparison.Ordinal), category));
        var (quote, with) = category switch { SqlServer => ("''", 2), _ => ("\\\"", 2) };
        foreach (var before in Enumerable.Range(1985 - at, 30))
            Assert.Equal(said, Head(statement.Replace("§", new string('x', before) + quote + new string('y', 50 * with), StringComparison.Ordinal), category));
    }

    [Fact]
    public void A_long_list_of_numbers_is_one_whatever_they_are()
    {
        // An embedding is some 1,500 of them, and the cut fell in one of them.
        string Embedded(int seed)
        {
            var random = new Random(seed);
            return "{\"id\":\"1\",\"vector\":[" + string.Join(",", Enumerable.Range(0, 1500).Select(_ => ((random.NextDouble() - 0.5) / Math.Pow(10, random.Next(8))).ToString("R", System.Globalization.CultureInfo.InvariantCulture))) + "],\"n\":1}";
        }

        Assert.Equal("{\"id\":\"{v}\",\"vector\":[{n}],\"n\":{n}}", Head(Embedded(1), CosmosDB));
        Assert.Equal(Head(Embedded(1), CosmosDB), Head(Embedded(2), CosmosDB));
    }

    [Theory]
    [InlineData("- ")]
    [InlineData("/ ")]
    [InlineData("[ ")]
    [InlineData("$ ")]
    [InlineData("\" ")]
    [InlineData("' ")]
    [InlineData("SET a ")]
    [InlineData("{ ")]
    public void A_long_line_is_gone_over_once(string piece)
    {
        // Four million characters in one line, with something at every step that could open a name, a comment or a value to its end.
        var statement = "SELECT " + string.Concat(Enumerable.Repeat(piece, 4_000_000 / piece.Length));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var category in new[] { SqlServer, PostgreSQL, MySQL, Database, CosmosDB })
            Head(statement, category);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed.TotalSeconds:N1} s");
    }

    [Theory]
    [InlineData(SqlServer, "SELECT [Owner's Name], [Total] FROM [Orders]\nWHERE 1 = 1", "SELECT [Owner's Name], [Address] FROM [Customers]\nWHERE 1 = 1")]
    [InlineData(SqlServer, "SELECT * FROM [Owner's Table] WHERE [Id] = @p\n-- Parameters: @p=1", "SELECT * FROM [Owner's Table] ORDER BY [Name]\n-- Parameters: @p=1")]
    [InlineData(MySQL, "UPDATE t SET note = 'it\\'s', paid = 1\nWHERE id = 1", "UPDATE t SET note = 'it\\'s', deleted = 1\nWHERE id = 1")]
    [InlineData(BigQuery, "# the customer's orders\nSELECT * FROM orders", "# the customer's invoices\nSELECT * FROM invoices")]
    [InlineData(SqlServer, "\nSELECT 1", "\nDELETE FROM T")]
    [InlineData(PostgreSQL, "UPDATE \"Stock\" SET \"Free\" = \"OnHand\"", "UPDATE \"Stock\" SET \"Free\" = \"Reserved\"")]
    [InlineData(Oracle, "SELECT * FROM \"T\" WHERE \"A\" = \"B\"", "SELECT * FROM \"T\" WHERE \"A\" = \"C\"")]
    [InlineData(SqlServer, "SET NOCOUNT ON\nINSERT INTO A VALUES (@p);\nSELECT SCOPE_IDENTITY();", "SET NOCOUNT ON\nDELETE FROM B WHERE x = @p;\nSELECT SCOPE_IDENTITY();")]
    [InlineData(CosmosDB, "SELECT VALUE {\"Name\": root[\"Name\"]} FROM root", "SELECT VALUE {\"Title\": root[\"Name\"]} FROM root")]
    [InlineData(CosmosDB, "SELECT VALUE {'Name': c.n} FROM c", "SELECT VALUE {'Title': c.n} FROM c")]
    [InlineData(Elasticsearch, "FROM \"orders-*\" | LIMIT 1", "FROM \"people-*\" | LIMIT 1")]
    [InlineData(CosmosDB, "SELECT * FROM c WHERE c.n IN (\"a\")", "SELECT * FROM c WHERE c.n IN (5)")]
    public void Two_statements_stay_two(string category, string one, string other) => Assert.NotEqual(Head(one, category), Head(other, category));

    /// <summary>How many values a list holds, their signs and how a number is spelled are what was sent, as in a document.</summary>
    [Theory]
    [InlineData(CosmosDB, "SELECT VALUE root FROM root WHERE (root[\"Name\"] IN (\"a\", \"b\"))", "SELECT VALUE root FROM root WHERE (root[\"Name\"] IN (\"a\", \"b\", \"c\"))")]
    [InlineData(SQL, "DELETE FROM T WHERE Id IN (@ids1,@ids2)", "DELETE FROM T WHERE Id IN (@ids1,@ids2,@ids3)")]
    [InlineData(SQL, "DELETE FROM T WHERE Id IN (?, ?)", "DELETE FROM T WHERE Id IN (?)")]
    [InlineData(SQL, "DELETE FROM T WHERE Id IN (1 , 2 ,\n  3) AND Kind = 5", "DELETE FROM T WHERE Id IN (1) AND Kind = 5")]
    [InlineData(SQL, "DELETE FROM T WHERE Id IN ( 'a' , 'b' )", "DELETE FROM T WHERE Id IN ( 'a' )")]
    [InlineData(PostgreSQL, "DELETE FROM T WHERE Id IN ($1, $2)", "DELETE FROM T WHERE Id IN ($1, $2, $3, $4)")]
    [InlineData(SqlServer, "DELETE FROM T WHERE Id IN (12345678901234567, 5)", "DELETE FROM T WHERE Id IN (12345678901234567, 12345678901234568, 5, 6)")]
    [InlineData(CosmosDB, "SELECT * FROM c ORDER BY VectorDistance(c.v, [0.12, -0.5, 3E-05])", "SELECT * FROM c ORDER BY VectorDistance(c.v, [-0.7, 0.1])")]
    [InlineData(CosmosDB, "SELECT VALUE root FROM root WHERE (root[\"Lat\"] > 51.5)", "SELECT VALUE root FROM root WHERE (root[\"Lat\"] > -0.1)")]
    [InlineData(CosmosDB, "SELECT VALUE root FROM root WHERE (root[\"On\"] = true)", "SELECT VALUE root FROM root WHERE (root[\"On\"] = false)")]
    [InlineData(SqlServer, "SELECT * FROM T WHERE Rate > 5E0", "SELECT * FROM T WHERE Rate > 7E0")]
    [InlineData(Oracle, "SELECT * FROM T WHERE Rate > 1.5E0d", "SELECT * FROM T WHERE Rate > 1.7E0d")]
    [InlineData(SqlServer, "INSERT INTO F VALUES (0x, 1)", "INSERT INTO F VALUES (0x7A, 1)")]
    public void A_statement_is_one_call_whatever_its_values_are(string category, string one, string other) => Assert.Equal(Head(one, category), Head(other, category));

    // ─── Statements made of pieces that say how they are read ─────

    private static string Text(Random random, params string[] odd) =>
        string.Concat(Enumerable.Range(0, random.Next(0, 5)).Select(_ => random.Next(3) == 0 ? odd[random.Next(odd.Length)] : random.Next(6) == 0 ? new string('x', random.Next(700)) : " " + Sent));

    /// <param name="OnlyNames">Whether a double-quoted string is a name wherever it stands; where it is not, one that something is compared with is a value.</param>
    /// <param name="Start">What the statement opens with.</param>
    private sealed record Dialect(string Category, Func<Random, string>[] Names, Func<Random, (string Written, string Read)>[] Values, bool OnlyNames = false, string Start = "SELECT");

    private static readonly string[] OddInAName = ["it's", " ", "--", "/*", "a", ";"], OddInAValue = ["\n", "\r\n", ";", "--", "/*", "*/", " ", "[", "]", "(", ")", "#", ",", "$$", "x"];

    private static Func<Random, string> Name(string open, string close) => random => open + "n" + string.Concat(Enumerable.Range(0, random.Next(3)).Select(_ => OddInAName[random.Next(OddInAName.Length)])) + "n" + close;
    private static Func<Random, (string, string)> Value(string open, string close, string read, params string[] odd) => random => (open + Text(random, [.. OddInAValue, .. odd]) + close, read);

    private static readonly Dialect[] Dialects =
    [
        new(SqlServer, [Name("[", "]"), Name("\"", "\"")], [Value("'", "'", "'{s}'", "''", "\"", "\\"), Value("N'", "'", "N'{s}'", "''", "\"")]),
        new(PostgreSQL, [Name("\"", "\"")], [Value("'", "'", "'{s}'", "''", "\"", "\\"), Value("E'", "'", "E'{s}'", "\\'", "''", "\\\\", "\""), Value("$q$", "$q$", "'{s}'", "'", "\"")], OnlyNames: true),
        new(MySQL, [Name("`", "`")], [Value("'", "'", "'{s}'", "''", "\\'", "\"", "\\\\"), Value("\"", "\"", "\"{v}\"", "\\\"", "'", "\\\\")]),
        new(SQLite, [Name("[", "]"), Name("\"", "\""), Name("`", "`")], [Value("'", "'", "'{s}'", "''", "\"", "\\")]),
        new(Oracle, [Name("\"", "\"")], [Value("'", "'", "'{s}'", "''", "\"", "\\"), Value("q'{", "}'", "q'{s}'", "'", "\""), Value("Q'!", "!'", "Q'{s}'", "'", "\"")], OnlyNames: true),
        new(ClickHouse, [Name("`", "`"), Name("\"", "\"")], [Value("'", "'", "'{s}'", "''", "\\'", "\"", "\\\\"), Value("$q$", "$q$", "'{s}'", "'", "\"", "\\")], OnlyNames: true),
        new(Spanner, [Name("`", "`")], [Value("'", "'", "'{s}'", "\\'", "\"", "\\\\"), Value("\"", "\"", "\"{v}\"", "\\\"", "'"), Value("'''", "'''", "'{s}'", "'x", "\\'", "\""), Value("\"\"\"", "\"\"\"", "\"{v}\"", "\"x", "'")]),
        new(BigQuery, [Name("`", "`")], [Value("'", "'", "'{s}'", "\\'", "\"", "\\\\"), Value("r\"", "\"", "r\"{v}\"", "'")]),
        new(CosmosDB, [random => "c" + Name("[\"", "\"]")(random)], [Value("'", "'", "'{s}'", "\\'", "\"", "\\\\"), Value("\"", "\"", "\"{v}\"", "\\\"", "'")]),
        // Of two apostrophes in brackets nobody can say whether they quote what is between them, where the dialect is not known.
        new(Database, [random => random.Next(2) == 0 ? "[n" + OddInAName[random.Next(OddInAName.Length)] + "n]" : "[nn]", Name("\"", "\"")], [Value("'", "'", "'{s}'", "''", "\"", "\\"), Value("q'{", "}'", "q'{s}'", "'", "\"")]),
        new(SQL, [Name("`", "`")], [Value("'", "'", "'{s}'", "''", "\\'", "\"", "\\\\"), Value("\"", "\"", "\"{v}\"", "\\\"", "\"\"", "'", "\\\\")], Start: "SELECT `n`"),
    ];

    private static readonly string[] Words = ["SELECT", "a", "FROM", "t", "WHERE", "AND", "b", "=", "<>", ",", "(", ")", "||", "+", "NOT", "NULL", "@p", "AS", "SET", "UPDATE"];

    private static (string Statement, string Read) Made(Random random, Dialect dialect)
    {
        var (statement, read, before) = (new StringBuilder(dialect.Start), new StringBuilder(dialect.Start), "");
        // What is compared with a double-quoted string is compared with a value, in a dialect that has it for a name too: rule 12 read it so.
        var compared = false;
        for (var pieces = random.Next(1, 14); pieces > 0; pieces--)
        {
            var (written, said) = random.Next(11) switch
            {
                0 or 1 => dialect.Values[random.Next(dialect.Values.Length)](random),
                2 => dialect.Names[random.Next(dialect.Names.Length)](random) is var name ? (name, System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ")) : default,
                3 => random.Next(4) switch
                {
                    0 => ("/* it's a \" */", "/* it's a \" */"),
                    1 => ("/*a='" + Sent + "',b='it\\'s " + Sent + "'*/", "/*a='{s}',b='{s}'*/"),
                    2 => (random.Next(100).ToString(), "{n}"),
                    _ => ("12.50", "{n}")
                },
                8 => List(random, dialect),
                9 => dialect.Names[random.Next(dialect.Names.Length)](random) is var chosen && System.Text.RegularExpressions.Regex.Replace(chosen, @"\s+", " ") is var shown
                    ? ($"IN (SELECT {chosen}, {chosen} FROM u)", $"IN (SELECT {shown}, {shown} FROM u)") : default,
                10 when dialect.Category == CosmosDB => dialect.Values[random.Next(dialect.Values.Length)](random) is var held ? ("{\"it's\": " + held.Written + ", 'n' : 5}", "{\"it's\": " + held.Read + ", 'n' : {n}}") : default,
                _ => Words[random.Next(Words.Length)] is var word ? (word, word) : default
            };
            // And a table in double quotes, that they hold names, as an alias in them is one: no value stands there.
            if (written[0] == '"' && before is "FROM" or "UPDATE" or "AS" && !dialect.OnlyNames)
                (written, said) = ("x", "x");
            if (!written.StartsWith("/*", StringComparison.Ordinal))
                before = written;
            if (compared && written[0] == '"' && !dialect.OnlyNames)
                said = "\"{v}\"";
            compared = written is "=" or "<>" || (compared && written.StartsWith("/*", StringComparison.Ordinal));
            statement.Append(random.Next(5) == 0 ? "  " : " ").Append(written);
            read.Append(' ').Append(said);
        }
        // What is behind the first line is no part of it.
        if (random.Next(2) == 0)
            statement.Append("\nFROM u -- it's " + Sent);
        return (statement.ToString(), read.ToString());
    }

    /// <summary>A list something is looked for in: one of each kind of value in a row, however many there are.</summary>
    private static (string Written, string Read) List(Random random, Dialect dialect)
    {
        var (gap, written, read) = (random.Next(2) == 0 ? "," : ", ", new List<string>(), new List<(string Said, char Kind)>());
        for (var values = random.Next(1, 7); values > 0; values--)
        {
            var (value, said) = random.Next(3) == 0 ? ((random.Next(200) - 100).ToString(), "{n}") : dialect.Values[random.Next(dialect.Values.Length)](random);
            written.Add(value);
            var kind = said.Contains("{s}", StringComparison.Ordinal) ? 's' : said.Contains("{v}", StringComparison.Ordinal) ? 'v' : 'n';
            if (read.Count == 0 || read[^1].Kind != kind)
                read.Add((said, kind));
        }
        return ($"IN ({string.Join(gap, written)})", $"IN ({string.Join(gap, read.Select(r => r.Said))})");
    }

    /// <summary>How many of each a test run makes; <c>KRONIKOL_STATEMENTS=1000000</c> for a longer look.</summary>
    private static readonly int Runs = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_STATEMENTS"), out var runs) ? runs : 6_000;

    [Fact]
    public void Random_statements_are_read_as_they_were_made()
    {
        for (var seed = 1; seed <= 2 * Runs; seed++)
        {
            var random = new Random(seed);
            var dialect = Dialects[random.Next(Dialects.Length)];
            var (statement, read) = Made(random, dialect);

            var head = Head(statement, dialect.Category);

            Assert.True(head == Kronikol.Reports.FailureText.Truncate(read, 120), $"seed {seed}, {dialect.Category}\nstatement: {statement}\nmade as:   {read}\nread as:   {head}");
            Assert.DoesNotContain(Sent, head, StringComparison.Ordinal);
        }
    }

    // ─── And documents ────────────────────────────────────────────

    private static readonly string[] Keys = ["id", "name", "it's", "a b", "lines", "x\"y", "true"];

    private static JsonNode? Node(Random random, int depth) => random.Next(depth > 3 ? 6 : 9) switch
    {
        0 => JsonValue.Create(Text(random, "'", "\"", "\\", "\n", ":", ",", "[", "{", "}", "\u20ac")),
        1 => JsonValue.Create(random.Next(-50, 5000)),
        2 => JsonValue.Create((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-9, 12))),
        3 => JsonValue.Create(random.Next(2) == 0),
        4 => null,
        5 => JsonValue.Create(Sent),
        6 or 7 => new JsonObject(Keys.OrderBy(_ => random.Next()).Take(random.Next(1, 5)).Select(key => KeyValuePair.Create(key, Node(random, depth + 1)))),
        _ => random.Next(2) == 0
            ? new JsonArray([.. Enumerable.Range(0, random.Next(0, 400)).Select(_ => (JsonNode?)JsonValue.Create(random.NextDouble() * 100))])
            : new JsonArray([.. Enumerable.Range(0, random.Next(0, 6)).Select(_ => Node(random, depth + 1))])
    };

    /// <summary>The document as rule 13 is to read it, from the tree and not from its text.</summary>
    private static string Read(JsonNode? node, string gap)
    {
        switch (node)
        {
            case null: return "null";
            case JsonObject fields: return "{" + string.Join("," + gap, fields.Select(f => JsonSerializer.Serialize(f.Key).Replace("\"true\"", "\"{b}\"", StringComparison.Ordinal) + ":" + gap + Read(f.Value, gap))) + "}";
            case JsonArray items:
                var read = new List<string>();
                foreach (var item in items)
                    if (Read(item, gap) is var said && (item is JsonObject or JsonArray || read.Count == 0 || read[^1] != said))
                        read.Add(said);
                return "[" + string.Join("," + gap, read) + "]";
            default: return node.GetValueKind() switch { JsonValueKind.String => "\"{v}\"", JsonValueKind.Number => "{n}", _ => "{b}" };
        }
    }

    private static string Written(JsonNode? node, string gap) => node switch
    {
        JsonObject fields => "{" + string.Join("," + gap, fields.Select(f => JsonSerializer.Serialize(f.Key) + ":" + gap + Written(f.Value, gap))) + "}",
        JsonArray items => "[" + string.Join("," + gap, items.Select(i => Written(i, gap))) + "]",
        null => "null",
        _ => node.ToJsonString()
    };

    [Fact]
    public void Random_documents_are_read_as_they_were_made()
    {
        for (var seed = 1; seed <= Runs; seed++)
        {
            var random = new Random(seed);
            var document = new JsonObject(Keys.OrderBy(_ => random.Next()).Take(random.Next(1, 6)).Select(key => KeyValuePair.Create(key, Node(random, 0))));
            var gap = random.Next(2) == 0 ? "" : " ";

            var head = Head(Written(document, gap), random.Next(2) == 0 ? CosmosDB : MongoDB);

            var read = Kronikol.Reports.FailureText.Truncate(Read(document, gap), 120);
            Assert.True(head == read, $"seed {seed}\ndocument: {Written(document, gap)}\nmade as:  {read}\nread as:  {head}");
        }
    }
}
