// The four rows of #168's table, at the default verbosity, on a real server: what Kronikol records for each call.
using Kronikol.Extensions.MongoDB; using Kronikol.Tracking; using MongoDB.Bson; using MongoDB.Driver; using System.Text.Json;
var admin = new MongoClient("mongodb://127.0.0.1:27217/?directConnection=true&retryWrites=false").GetDatabase("admin");
for (var tries = 0; tries < 60 && !(await admin.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1))).GetValue("isWritablePrimary", false).AsBoolean; tries++)
{
    if (tries == 0) try { await admin.RunCommandAsync<BsonDocument>(BsonDocument.Parse("{ replSetInitiate: { _id: 'rs0', members: [{ _id: 0, host: 'localhost:27217' }] } }")); } catch (MongoCommandException e) { Console.WriteLine("initiate: " + e.Message); }
    await Task.Delay(500);
}
var subscriber = new MongoDbTrackingSubscriber(new MongoDbTrackingOptions { ServiceName = "MongoDB", CurrentTestInfoFetcher = () => ("t", "t0") });
var settings = MongoClientSettings.FromConnectionString("mongodb://127.0.0.1:27217/?directConnection=true&serverSelectionTimeoutMS=8000");
settings.ClusterConfigurator = cb => subscriber.Subscribe(cb);
var db = new MongoClient(settings).GetDatabase("issue168"); 
var plain = new MongoClient("mongodb://127.0.0.1:27217/?directConnection=true").GetDatabase("issue168"); plain.DropCollection("Funding"); plain.DropCollection("LoanDetails");
BsonDocument Doc(int id, string amount) => new() { { "_id", id }, { "LoanId", ObjectId.Parse("65a1b2c3d4e5f60718293a4b") }, { "CurrentAmount", new BsonDecimal128(Decimal128.Parse(amount)) }, { "At", new BsonDateTime(new DateTime(2026, 1, 2, 3, 4, 5, 6, DateTimeKind.Utc)) }, { "Seq", new BsonInt64(9007199254740993) }, { "Text", amount } };
var funding = db.GetCollection<BsonDocument>("Funding"); var loans = db.GetCollection<BsonDocument>("LoanDetails");
await funding.InsertManyAsync([Doc(1, "250.00"), Doc(2, "1000.50"), Doc(3, "75000.25")]);
await funding.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", 1), Builders<BsonDocument>.Update.Set("CurrentAmount", new BsonDecimal128(Decimal128.Parse("250.00"))));
await loans.InsertOneAsync(Doc(7, "1200.00"));
await loans.FindOneAndUpdateAsync(Builders<BsonDocument>.Filter.Eq("_id", 7), Builders<BsonDocument>.Update.Set("CurrentAmount", new BsonDecimal128(Decimal128.Parse("400.00"))));
await (await loans.FindAsync(Builders<BsonDocument>.Filter.Gt("CurrentAmount", new BsonDecimal128(Decimal128.Parse("1"))))).ToListAsync();
Console.OutputEncoding = System.Text.Encoding.UTF8;
var rows = RequestResponseLogger.RequestAndResponseLogs.Select(l => new Dictionary<string, object?> { ["type"] = l.Type.ToString(), ["method"] = l.Method.Value?.ToString(), ["uri"] = l.Uri.ToString(), ["content"] = l.Content, ["rr"] = l.RequestResponseId.ToString(), ["cat"] = l.DependencyCategory }).ToArray();
Console.WriteLine("ROWS " + JsonSerializer.Serialize(rows));
