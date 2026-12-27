import io,os,shutil,sys
S=sys.argv[1]; W=sys.argv[2]
T='src/Kronikol/Tracking/'; C=T+'HybridCacheCarrier.cs'
def value(f,decl): return (f,'FlowValue<'+decl,'AsyncLocal<'+decl)
M={
 # what is carried: one ambient value at a time left out of the list
 'value-identity':[value(T+'TestIdentityScope.cs','(string Name, string Id)?> CurrentIdentity')],
 'value-scope-mark':[value(T+'TestIdentityScope.cs','object?> CurrentMark')],
 'value-inbound-trace':[value(T+'TestIdentityScope.cs','Guid?> CurrentInboundTrace')],
 'value-detached-flow':[value(T+'TestIdentityScope.cs','DetachedFlow?> Flow')],
 'value-from-message':[value(T+'TestIdentityScope.cs','bool> FromMessage')],
 'value-phase':[value(T+'TestPhaseContext.cs','TestPhase> CurrentPhase')],
 'value-step':[value(T+'StepCollector.cs','CollectedStep?> FlowStep')],
 'value-ambient-trace':[value(T+'TrackingTraceContext.cs','Guid?> Current')],
 'value-store':[value(T+'RequestResponseLogger.cs','ConcurrentQueue<RequestResponseLog>?> IsolatedStore')],
 'value-request-focus':[('src/Kronikol/DiagramFocus.cs','Tracking.FlowValue<FocusHolder> PendingRequestFocus','AsyncLocal<FocusHolder> PendingRequestFocus')],
 'value-response-focus':[('src/Kronikol/DiagramFocus.cs','Tracking.FlowValue<FocusHolder> PendingResponseFocus','AsyncLocal<FocusHolder> PendingResponseFocus')],
 # the request and the framework
 'request-trace-not-given':[(T+'CallersFlow.cs','Request = ServedRequest.Of(accessor) ?? Current?.Request;','Request = (ServedRequest.Of(accessor) ?? Current?.Request) is { } r ? r with { Trace = null } : null;')],
 'request-not-given':[(T+'CallersFlow.cs','Request = ServedRequest.Of(accessor) ?? Current?.Request;','Request = null;')],
 'fetcher-asked-here':[(T+'TestInfoResolver.cs',': CallersFlow.Current is { } callers ? callers.Ask(currentTestInfoFetcher) : currentTestInfoFetcher();',': currentTestInfoFetcher();')],
 'step-type-asked-here':[(T+'TestTrackingMessageHandler.cs','CallersFlow.Current is { } callers ? callers.Ask(_currentStepTypeFetcher) : _currentStepTypeFetcher();','_currentStepTypeFetcher();')],
 'nested-asks-the-fetch':[(T+'CallersFlow.cs','_first = Current?._first ?? _context;','_first = _context;')],
 'caller-not-put-back':[(T+'CallersFlow.cs','            ExecutionContext.Restore(_context);','            return;')],
 'uncut-fetch-not-given':[(T+'CallersFlow.cs','if (_context is null || ReferenceEquals(Current, this))\n            return;','if (_context is null || ReferenceEquals(Current, this) || ReferenceEquals(ExecutionContext.Capture(), _context))\n            return;')],
 # the cache
 'state-type-varies-with-factory':[(C,'var carried = typeof(Carried<>).MakeGenericType(generics[0]);','var carried = typeof(Carried<>).MakeGenericType(typeof(Boxed<>).MakeGenericType(generics[0]));'),
   (C,'GetMethod(nameof(Carry))!.MakeGenericMethod(generics[0]));','GetMethod(nameof(CarryBoxed))!.MakeGenericMethod(generics[0]));'),
   (C,'GetMethod(nameof(WithContext))!.MakeGenericMethod(generics[0],','GetMethod(nameof(WithContextBoxed))!.MakeGenericMethod(generics[0],'),
   (C,'GetMethod(nameof(Left))!.MakeGenericMethod(generics[0]));','GetMethod(nameof(LeftBoxed))!.MakeGenericMethod(generics[0]));'),
   (C,'    public static void Left<TState>(Carried<TState> carried) => carried.Flow.Leave();','''    public static void Left<TState>(Carried<TState> carried) => carried.Flow.Leave();
    public readonly record struct Boxed<TState>(TState Value);
    public static void LeftBoxed<TState>(Carried<Boxed<TState>> carried) => carried.Flow.Leave();
    public Carried<Boxed<TState>> CarryBoxed<TState>(ref string key, TState state, Delegate factory) => Carry(ref key, new Boxed<TState>(state), factory);
    public static Func<Carried<Boxed<TState>>, TContext, CancellationToken, ValueTask<T>> WithContextBoxed<TState, TContext, T>() => static (carried, context, token) => { carried.Begin(); return ((Func<TState, TContext, CancellationToken, ValueTask<T>>)carried.Factory)(carried.State.Value, context, token); };''')],
 'runner-async':[(C,'''Run = static (carried, token) =>
        {
            carried.Begin();
            return ((Func<TState, CancellationToken, ValueTask<T>>)carried.Factory)(carried.State, token);''','''Run = static async (carried, token) =>
        {
            carried.Begin();
            return await ((Func<TState, CancellationToken, ValueTask<T>>)carried.Factory)(carried.State, token);'''),(C,'if (Fetches.Remove(key, out var flow))\n            flow.Resume();','')],
 'l2-read-not-given':[(C,'if (Fetches.Remove(key, out var flow))\n            flow.Resume();','')],
 'l2-one-string-for-all':[(C,'HybridCacheCarrier.Fetches.Add(key = new string(key), flow);','HybridCacheCarrier.Fetches.AddOrUpdate(key, flow);')],
 'l2-in-memory-wrapped':[(C,' || service.GetType() == typeof(MemoryDistributedCache)','')],
 'no-identity-passes-through':[(C,'''        var carried = Carry(ref key, state, factory);
        // A key''','''        if (TestIdentityScope.Current is null) return inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
        var carried = Carry(ref key, state, factory);
        // A key''')],
 'any-cache-wrapped':[(C,'if (!IsTheDefault(instance)) continue;','{ }'),(C,'type.FullName != DefaultCache) continue;','type is null) continue;'),(C,'return IsTheDefault(cache) ? CarryingHybridCache','return cache is HybridCache ? CarryingHybridCache')],
 'newer-overload-not-forwarded':[(C,'if (newer.Length == 0) return','if (newer.Length >= 0) return')],
}
for name,edits in M.items():
    for f,a,b in edits:
        n=io.open(f'{W}/{f}',encoding='utf-8',newline='').read().count(a); assert n==1,(name,f,n,a[:70])
os.makedirs(S,exist_ok=True)
for name,edits in M.items():
    root=f'{S}/{name}'; os.makedirs(root+'/src')
    for f in ['Directory.Build.props','LICENSE','THIRD-PARTY-NOTICES.md','icon.png','nuget-readme.md']: shutil.copy(f'{W}/{f}',root)
    shutil.copytree(W+'/src/Kronikol',root+'/src/Kronikol',ignore=shutil.ignore_patterns('bin','obj'))
    for f,a,b in edits:
        p=f'{root}/{f}'; t=io.open(p,encoding='utf-8',newline='').read(); assert t.count(a)==1,(name,f,t.count(a),a[:70]); io.open(p,'w',encoding='utf-8',newline='').write(t.replace(a,b))
print(len(M),'mutants written')
