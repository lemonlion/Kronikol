// Feeds the output a step printed to the Azure Pipelines agent's own command manager (Microsoft's published binaries),
// line by line, as NodeHandler.OnDataReceived does, and says what the agent did with it. The job around it is a stand-in
// that records; nothing is sent anywhere.  usage: agentcheck <agent-bin> [--container <hostWork>=<containerWork>] <output-file>...
using System.Reflection; using System.Runtime.Loader;
var bin = args[0]; AssemblyLoadContext.Default.Resolving += (c, n) => { var p = Path.Combine(bin, n.Name + ".dll"); return File.Exists(p) ? c.LoadFromAssemblyPath(p) : null; };
return Check.Run(args.Skip(1).ToArray());
static class Check { public static int Run(string[] a) => Harness.Main2(a); }
