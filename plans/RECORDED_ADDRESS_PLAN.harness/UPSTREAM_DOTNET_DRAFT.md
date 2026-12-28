# The report of F12 for dotnet/runtime

Filed as [dotnet/runtime#139934](https://github.com/dotnet/runtime/issues/139934) on 2026-12-28, on the owner's answer to the plan's Q5, after its
repro was run again on 10.0.12 and 11.0.1. Searched on 2026-12-27 for an existing report and found none. The nearest are dotnet/runtime#94572 (a drive path written twice, fixed
in 11.0) and dotnet/runtime#134839 (a fuzzing report whose four `Uri` findings are others).

**Title:** Uri drops an escaped space at the end of a path or query that also holds a non-ASCII character (regression in .NET 11)

### Description

`new Uri("http://h/caf%C3%A9/foo%20")` loses its `%20` on .NET 11.0.1. .NET 10 keeps it. `HttpClient` then asks the server for
another path than the one it was given.

### Reproduction Steps

```csharp
foreach (var text in new[] { "http://h/foo%20", "http://h/caf%C3%A9/foo%20", "http://h/caf%C3%A9?q=foo%20", "http://h/caf%C3%A9/foo%20?a=1" })
    Console.WriteLine($"{text} -> {new Uri(text).AbsoluteUri}");
```

### Expected behavior

.NET 10.0.16 returns each address as it was written:

```
http://h/foo%20 -> http://h/foo%20
http://h/caf%C3%A9/foo%20 -> http://h/caf%C3%A9/foo%20
http://h/caf%C3%A9?q=foo%20 -> http://h/caf%C3%A9?q=foo%20
http://h/caf%C3%A9/foo%20?a=1 -> http://h/caf%C3%A9/foo%20?a=1
```

### Actual behavior

.NET 11.0.1 (linux-x64) drops the space from the second and the third:

```
http://h/foo%20 -> http://h/foo%20
http://h/caf%C3%A9/foo%20 -> http://h/caf%C3%A9/foo
http://h/caf%C3%A9?q=foo%20 -> http://h/caf%C3%A9?q=foo
http://h/caf%C3%A9/foo%20?a=1 -> http://h/caf%C3%A9/foo%20?a=1
```

### Regression?

Yes, from .NET 10.

### Known Workarounds

None found that keeps the address. An empty query after the space (`foo%20?`) keeps it but is another address.

### Configuration

.NET 11.0.1 and 10.0.12 in Microsoft's SDK images (linux-x64), and 10.0.16 on Windows 11 x64.

### Other information

It takes both: a `%20` at the very end, and a non-ASCII character (escaped or not) in the path or the query. Of 75 addresses I
tried that end in `%20`, the 33 that also hold such a character lose it, and the other 42 keep it.

It looks like #122038. `ParseRemaining_RecreateNormalizedString` writes the normalized string, in which the `%20` is a space by
then, and `ParseRemaining` goes on to skip that string's trailing whitespace. .NET 10 skipped it only where the normalization had changed
nothing (`if (_string == _originalUnicodeString)`), except in a fragment.
