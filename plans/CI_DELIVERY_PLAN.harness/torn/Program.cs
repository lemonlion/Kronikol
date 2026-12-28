// torn <console|raw> <id>: what a logger prints at the end of a run, 4,000 times, from one moment on, into a stdout other processes share.
var raw = args[0] == "raw"; var filler = new string('x', 700); var o = Console.OpenStandardOutput();
void Raw(string s) { var b = System.Text.Encoding.UTF8.GetBytes(s); o.Write(b, 0, b.Length); o.Flush(); }
var start = DateTimeOffset.FromUnixTimeSeconds(long.Parse(args[2])); while (DateTimeOffset.UtcNow < start) Thread.SpinWait(100);
for (var i = 0; i < 4000; i++)
{
    var command = $"##vso[artifact.upload containerfolder=TestReports;artifactname=TestReports]/home/vsts/work/_temp/kronikol-{args[1]}{i:0000}/{new string('p', 120)}/END";
    if (raw) { Raw("\n" + filler + "\n"); Raw("\n" + command + "\n"); } else Console.Out.Write("\n" + filler + "\n" + command + "\n");
}
