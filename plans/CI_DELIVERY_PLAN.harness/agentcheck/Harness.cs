using System.Reflection; using Agent.Sdk; using Agent.Sdk.Knob; using Microsoft.TeamFoundation.DistributedTask.WebApi; using Microsoft.VisualStudio.Services.Agent; using Microsoft.VisualStudio.Services.Agent.Worker;
public class Recorder : DispatchProxy
{
    public IHostContext Host; public Variables Vars; public List<string> Log = []; public List<(string Type, string Name, string Path)> Attached = [];
    public TaskResult? Command; public List<IAsyncCommandContext> Async = []; public List<TaskRestrictions> Restrict = []; public List<ServiceEndpoint> Ends = []; public string HostWork, ContainerWork;
    protected override object Invoke(MethodInfo m, object[] a)
    {
        switch (m.Name)
        {
            case "get_Variables": return Vars; case "get_CommandResult": return Command; case "set_CommandResult": Command = (TaskResult?)a[0]; return null;
            case "get_AsyncCommands": return Async; case "get_Restrictions": return Restrict; case "get_Endpoints": return Ends; case "GetHostContext": return Host; case "get_Id": return Guid.Empty;
            case "Write": Log.Add($"{a[0]}{a[1]}"); return 0L; case "AddIssue": Log.Add($"##[{((Issue)a[0]).Type}]{((Issue)a[0]).Message}"); return null;
            case "QueueAttachFile": Attached.Add(((string)a[0], (string)a[1], (string)a[2])); return null;
            // A container step sees the work folder under another path, and nothing else of the host's.
            case "TranslateToHostPath": var p = (string)a[0]; return ContainerWork != null && p.Replace('\\', '/').StartsWith(ContainerWork, StringComparison.Ordinal) ? HostWork + p[ContainerWork.Length..] : p;
            case "get_CancellationToken": return CancellationToken.None; case "GetVariableValueOrDefault": return null; case "GetScopedEnvironment": return new SystemEnvironment(); case "get_WriteDebug": return false;
        }
        var t = m.ReturnType; return t == typeof(void) || !t.IsValueType ? null : Activator.CreateInstance(t);
    }
}
static class Harness
{
    public static int Main2(string[] args)
    {
        string host = null, cont = null; var files = args.ToList(); var restricted = files.Remove("--restricted"); var hostType = files.Remove("--release") ? "release" : "build";
        if (files.Count > 1 && files[0] == "--container") { var kv = files[1].Split('=', 2); host = kv[0]; cont = kv[1]; files.RemoveRange(0, 2); }
        using var hc = new HostContext(HostType.Worker);
        var manager = hc.GetService<IWorkerCommandManager>();
        Console.WriteLine($"agent {typeof(WorkerCommandManager).Assembly.GetName().Version}, {typeof(WorkerCommandManager).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version}");
        foreach (var file in files)
        {
            var ctx = DispatchProxy.Create<IExecutionContext, Recorder>(); var r = (Recorder)(object)ctx; r.Host = hc; r.HostWork = host; r.ContainerWork = cont;
            r.Vars = new Variables(hc, new Dictionary<string, VariableValue> { ["system.hosttype"] = hostType, ["system.teamProjectId"] = Guid.NewGuid().ToString(), ["build.buildId"] = "5000", ["build.containerId"] = "9", ["system.jobId"] = Guid.NewGuid().ToString() }, out _);
            r.Ends.Add(new ServiceEndpoint { Name = "SystemVssConnection", Url = new Uri("http://127.0.0.1:9/"), Authorization = new EndpointAuthorization { Scheme = "OAuth", Parameters = { ["AccessToken"] = "none" } } });
            if (restricted) r.Restrict.Add(new TaskRestrictions { Commands = new TaskCommandRestrictions { Mode = TaskCommandMode.Restricted } });
            var acted = 0; foreach (var line in File.ReadLines(file)) if (manager.TryProcessCommand(ctx, line)) acted++;
            Console.WriteLine($"\n{Path.GetFileName(file)}: the agent acted on {acted} line(s); summary sections {r.Attached.Count(x => x.Type.Equals("DistributedTask.Core.Summary", StringComparison.OrdinalIgnoreCase))}; uploads started {r.Async.Count}; step result from commands: {r.Command?.ToString() ?? "unchanged"}");
            foreach (var x in r.Attached) Console.WriteLine($"  section \"{x.Name}\" from {(File.Exists(x.Path) ? "a file that exists" : "a missing file")}");
            foreach (var l in r.Log.Where(l => l.StartsWith("##[error]") || l.StartsWith("##[Error]") || l.StartsWith("##[warning]") || l.StartsWith("##[Warning]")).Distinct().Take(4)) Console.WriteLine("  " + (l.Length > 260 ? l[..260] + "…" : l));
        }
        return 0;
    }
}
