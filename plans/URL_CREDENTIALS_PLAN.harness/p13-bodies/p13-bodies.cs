#:package Kronikol@5.35.2
#:property TargetFramework=net10.0
#:property PublishAot=false
// The two patterns the wiki is to give for bodies, which the preset leaves alone, on the published 5.35.2: a signed URL in a
// JSON body, whose "&" a serializer may write as \u0026, and the secrets of a form.
using Kronikol.Tracking;

var policy = CaptureRedaction.Secrets()
    .RedactContent(@"(?<=(?:[?&]|\\u0026)(?:sig|signature|x-amz-signature|x-goog-signature)=)[^&""\\\s]+")
    .RedactContent(@"(?<=(?:^|&)(?:client_secret|client_assertion|password|refresh_token)=)[^&]+");
(string Body, string Want)[] cases =
[
    ("""{"url":"https://acct.example/c/b?sv=1&sig=S3CRET%3D&se=2","size":3}""", """{"url":"https://acct.example/c/b?sv=1&sig=[REDACTED]&se=2","size":3}"""),
    ("""{"url":"https://acct.example/c/b?sv=1\u0026sig=S3CRET%3D"}""", """{"url":"https://acct.example/c/b?sv=1\u0026sig=[REDACTED]"}"""),
    ("""{"url":"https://b.s3.example/k?X-Amz-Date=1\u0026X-Amz-Signature=S3CRET\u0026X-Amz-Expires=60"}""", """{"url":"https://b.s3.example/k?X-Amz-Date=1\u0026X-Amz-Signature=[REDACTED]\u0026X-Amz-Expires=60"}"""),
    ("grant_type=client_credentials&client_id=app&client_secret=S3CRET&scope=a", "grant_type=client_credentials&client_id=app&client_secret=[REDACTED]&scope=a"),
    ("password=S3CRET&username=ada", "password=[REDACTED]&username=ada"),
    ("""{"design":"sig=nature","signature":"kept: a member is no parameter"}""", """{"design":"sig=nature","signature":"kept: a member is no parameter"}"""),
];
var wrong = 0;
foreach (var (body, want) in cases)
{
    var got = policy.Apply(new RequestResponseLog("t", "t", HttpMethod.Post, body, new Uri("https://h.example/"), [], "S", "C", RequestResponseType.Request, Guid.Empty, Guid.Empty, false))!.Content;
    if (got != want) { wrong++; Console.WriteLine($"WRONG {body}\n  got {got}"); }
}
Console.WriteLine($"{cases.Length - wrong} of {cases.Length} bodies as wanted");
