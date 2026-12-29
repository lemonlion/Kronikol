Console.WriteLine(System.Runtime.InteropServices.RuntimeInformation.OSDescription + ", " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
Console.WriteLine("entry assembly: " + System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name);
Console.WriteLine("base directory: " + AppContext.BaseDirectory);
Console.WriteLine("beside it: " + string.Join(", ", Directory.GetFiles(AppContext.BaseDirectory, "*.deps.json").Select(Path.GetFileName).Order()));
Console.WriteLine("APP_CONTEXT_DEPS_FILES: " + AppContext.GetData("APP_CONTEXT_DEPS_FILES"));
Console.WriteLine("Path.PathSeparator: " + Path.PathSeparator);
