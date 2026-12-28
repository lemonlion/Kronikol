#:package Kronikol.Extensions.DynamoDB@5.37.0
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
// What Kronikol records of DynamoDB calls made by the real AWS SDK against DynamoDB Local, written as a report. usage: dotnet run dynamo.cs -- <report.json>
using Amazon.DynamoDBv2; using Amazon.DynamoDBv2.Model; using Amazon.Runtime; using Kronikol.Extensions.DynamoDB; using Kronikol.Tracking; using System.Text.Json;
var config = new AmazonDynamoDBConfig { ServiceURL = "http://127.0.0.1:8168" };
config.WithTestTracking(new DynamoDbTrackingMessageHandlerOptions { ServiceName = "DynamoDB", CallerName = "Api", CurrentTestInfoFetcher = () => ("t", "t0") });
var db = new AmazonDynamoDBClient(new BasicAWSCredentials("x", "y"), config);
try { await db.DeleteTableAsync("Orders"); } catch (ResourceNotFoundException) { }
await db.CreateTableAsync(new CreateTableRequest { TableName = "Orders", KeySchema = [new("Id", KeyType.HASH)], AttributeDefinitions = [new("Id", ScalarAttributeType.S)], BillingMode = BillingMode.PAY_PER_REQUEST });
foreach (var (id, total, status, at) in new[] { ("a", "250.00", "Ready", "2026-12-27T09:41:43.138Z"), ("b", "1000.50", "Shipped", "2026-12-27T11:41:44+02:00"), ("c", "75000.25", "Ready", "2027-01-02T00:00:00Z") })
  await db.PutItemAsync("Orders", new() { ["Id"] = new() { S = id }, ["Total"] = new() { N = total }, ["Status"] = new() { S = status }, ["At"] = new() { S = at }, ["Live"] = new() { BOOL = id != "c" }, ["Gone"] = new() { NULL = true },
    ["Address"] = new() { M = new() { ["City"] = new() { S = "Leeds" } } }, ["Lines"] = new() { L = [new() { N = "1" }, new() { N = "2" }] }, ["Big"] = new() { N = "12345678901234567890123456789012345678" } });
foreach (var id in new[] { "a", "b", "c" }) await db.GetItemAsync("Orders", new() { ["Id"] = new() { S = id } });
await db.ScanAsync(new ScanRequest("Orders"));
var logs = RequestResponseLogger.RequestAndResponseLogs;
var calls = logs.Select(l => new Dictionary<string, object?> { ["type"] = l.Type.ToString(), ["method"] = l.Method.Value?.ToString(), ["uri"] = l.Uri.ToString(), ["serviceName"] = l.ServiceName, ["callerName"] = l.CallerName, ["dependencyCategory"] = l.DependencyCategory,
  ["requestResponseId"] = l.RequestResponseId.ToString(), ["traceId"] = l.TraceId.ToString(), ["timestamp"] = "2026-12-28T10:00:00.0000000+00:00", ["statusCode"] = l.Type == RequestResponseType.Response ? 200 : null, ["content"] = l.Content }.Where(m => m.Value is not null).ToDictionary()).ToList();
File.WriteAllText(args[0], JsonSerializer.Serialize(new { formatVersion = 1, kronikolVersion = "5.37.0", features = new[] { new { name = "F", scenarios = new[] { new { id = "t0", stableId = "aaaaaaaaaaaaaaaa", name = "S", result = "Passed", httpInteractions = calls } } } } }));
Console.WriteLine($"{logs.Length} entries; a GetItem's reply: {logs.Last(l => l.Method.Value?.ToString() == "GetItem" && l.Type == RequestResponseType.Response).Content}");
