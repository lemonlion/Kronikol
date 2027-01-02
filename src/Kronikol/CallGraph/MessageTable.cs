namespace Kronikol.CallGraph;

/// <summary>
/// What the table says of a label: a publish; a receive the subject asked for (a pull, whatever its client calls it); a
/// delivery handed to the subject (a push: its client called its handler, or the tracker logs the message as the broker's
/// arrow into it); neither (settlement, management); or a label it does not know.
/// </summary>
internal enum MessageLabelKind
{
    Publishes,
    Receives,
    Delivers,
    Neither,
    Unknown
}

/// <summary>
/// The direction and destination of a message call, by URI scheme (plans/SERVICE_CARD_PLAN.md 4.2, F18). Each row is
/// built from its tracker's classifier: every label it can write, for each operation at each verbosity, maps back to its
/// operation, so a label that changes with verbosity (<c>Receive ← q</c>, <c>Receive (×3) ← q</c>, <c>Receive</c>) is
/// still read, and each broker package's tests hold its row to its classifier. A label the table does not know (a
/// capturer newer than this build) is <see cref="MessageLabelKind.Unknown"/>, never a publish.
///
/// <para>The destination is where the scheme's tracker writes it: the first path segment, the last for Pub/Sub (whose Raw
/// URI is the full resource name), or the authority for Service Bus's queue and EventBridge's bus (which an operation key
/// that drops the authority does not see). A scheme outside the table (the generic <c>MessageTracker</c>, an
/// application's own) gives its last path segment, else its authority.</para>
/// </summary>
internal static class MessageTable
{
    private enum Place
    {
        FirstSegment,
        LastSegment,
        Authority
    }

    private sealed record Row(Place Destination, (string Prefix, MessageLabelKind Kind)[] Labels, string[] Placeholders, bool DeliveryIsFromTheConsumer = false);

    private static (string, MessageLabelKind)[] Labels(string[] publishes, string[] receives, string[] neither, string[]? delivers = null) =>
    [
        .. publishes.Select(p => (p, MessageLabelKind.Publishes)),
        .. receives.Select(p => (p, MessageLabelKind.Receives)),
        .. neither.Select(p => (p, MessageLabelKind.Neither)),
        .. (delivers ?? []).Select(p => (p, MessageLabelKind.Delivers))
    ];

    // Each list is the labels the classifier writes, enum names at Raw and Summarised and the words its Detailed labels lead
    // with: KafkaOperationClassifier, EventHubsOperationClassifier, ServiceBusOperationClassifier, PubSubOperationClassifier,
    // SqsOperationClassifier, SnsOperationClassifier, StorageQueueOperationClassifier, MassTransitOperationClassifier,
    // EventBridgeOperationClassifier.
    private static readonly Dictionary<string, Row> Rows = new(StringComparer.OrdinalIgnoreCase)
    {
        // Every consume is logged as the broker's delivery (KafkaTracker), so the subject's own call is a produce or neither.
        ["kafka"] = new(Place.FirstSegment, Labels(
            ["Produce", "ProduceAsync"],
            [],
            ["Subscribe", "Unsubscribe", "Commit", "Flush", "InitTransactions", "BeginTransaction", "CommitTransaction", "AbortTransaction",
             "SendOffsetsToTransaction", "Init Txn", "Begin Txn", "Commit Txn", "Abort Txn", "Send Offsets"],
            ["Consume"]), []),
        // Read is the consumer client's own call. Process is a handler a processor calls, which nothing in the package logs; a
        // consumer's hand-called tracker does, from the handler to the hub.
        ["eventhubs"] = new(Place.FirstSegment, Labels(
            ["Send", "SendBatch"],
            ["ReadEvents", "ReadEventsFromPartition", "Read"],
            ["CreateBatch", "GetPartitionIds", "GetEventHubProperties", "GetPartitionProperties", "StartProcessing", "StopProcessing"],
            ["ProcessEvent", "Process"]), ["unknown"], DeliveryIsFromTheConsumer: true),
        ["servicebus"] = new(Place.Authority, Labels(
            ["Send", "SendBatch", "Schedule"],
            ["Receive", "ReceiveBatch", "Peek"],
            ["CancelSchedule", "Complete", "Abandon", "DeadLetter", "Defer", "RenewMessageLock", "RenewSessionLock", "RenewLock",
             "GetSessionState", "SetSessionState", "StartProcessing", "StopProcessing"]), ["unknown"]),
        // Raw writes the full resource name, projects/{project}/topics/{topic}; the others its last segment alone.
        // Receive is the subscriber calling the application's handler (TrackingSubscriberClient), for as long as it runs. Pull is
        // the application's own call.
        ["pubsub"] = new(Place.LastSegment, Labels(
            ["Publish", "PublishBatch"],
            ["Pull"],
            ["Acknowledge", "Ack", "ModifyAckDeadline", "StartSubscriber", "StopSubscriber"],
            ["Receive"]), ["unknown"], DeliveryIsFromTheConsumer: true),
        ["sqs"] = new(Place.FirstSegment, Labels(
            ["SendMessage", "SendMessageBatch"],
            ["ReceiveMessage"],
            ["DeleteMessage", "DeleteMessageBatch", "ChangeMessageVisibility", "ChangeMessageVisibilityBatch", "CreateQueue", "DeleteQueue",
             "GetQueueUrl", "GetQueueAttributes", "SetQueueAttributes", "PurgeQueue", "ListQueues"]), []),
        // SNS delivers through the subscriber's own transport, so the subject receives nothing from it.
        ["sns"] = new(Place.FirstSegment, Labels(
            ["Publish", "PublishBatch"],
            [],
            ["Subscribe", "Unsubscribe", "CreateTopic", "DeleteTopic", "ListTopics", "ListSubscriptions", "ListSubscriptionsByTopic",
             "GetTopicAttributes", "SetTopicAttributes", "ConfirmSubscription"]), []),
        ["storagequeue"] = new(Place.FirstSegment, Labels(
            ["SendMessage", "Send"],
            ["ReceiveMessages", "PeekMessages", "Receive", "Peek"],
            ["DeleteMessage", "UpdateMessage", "ClearMessages", "Delete", "Update", "Clear", "CreateQueue", "DeleteQueue", "GetProperties",
             "SetMetadata", "ListQueues"]), []),
        // Every consume is logged as the broker's delivery (MassTransitTracker); a fault is no message, even where its
        // Detailed label starts as a send's does, so the longer prefixes are read first.
        ["masstransit"] = new(Place.FirstSegment, Labels(
            ["Send", "Publish", "→"],
            [],
            ["SendFault", "PublishFault", "ConsumeFault", "Send Fault", "Publish Fault", "Consume Fault"],
            ["Consume", "←"]), ["unknown"]),
        ["eventbridge"] = new(Place.Authority, Labels(
            ["PutEvents", "PutPartnerEvents"],
            [],
            ["TestEventPattern", "PutRule", "DeleteRule", "DescribeRule", "EnableRule", "DisableRule", "ListRules", "PutTargets", "RemoveTargets",
             "ListTargetsByRule", "CreateEventBus", "DeleteEventBus", "DescribeEventBus", "ListEventBuses", "CreateArchive", "DeleteArchive",
             "DescribeArchive", "ListArchives", "StartReplay", "DescribeReplay", "ListReplays", "CreateApiDestination", "CreateConnection",
             "TagResource", "UntagResource", "ListTagsForResource", "ManageRule", "ManageTargets", "ManageBus"]), [])
    };

    /// <summary>The scheme is a row of the table: a call that uses it between the subject and another party is a message call.</summary>
    internal static bool HasScheme(string? scheme) => scheme is not null && Rows.ContainsKey(scheme);

    /// <summary>
    /// What a label of <paramref name="scheme"/>'s tracker is. A label is read by its operation, the longest of the row's
    /// prefixes it equals or starts with before a space, a bracket or an arrow, so <c>Send</c> never reads <c>SendBatch</c>
    /// and <c>Send Fault OrderPlaced</c> is a fault, not a send.
    /// </summary>
    internal static MessageLabelKind Read(string? scheme, string? label)
    {
        if (scheme is null || label is null || !Rows.TryGetValue(scheme, out var row))
            return MessageLabelKind.Unknown;

        var text = label.Trim();
        var best = (Length: -1, Kind: MessageLabelKind.Unknown);
        foreach (var (prefix, kind) in row.Labels)
            if (prefix.Length > best.Length && Leads(text, prefix))
                best = (prefix.Length, kind);
        return best.Kind;
    }

    /// <summary>
    /// What a tracker's own label on <paramref name="uri"/> is: <see cref="Read"/> by the row of its scheme. MassTransit at Raw writes
    /// the transport's address, whose scheme no row holds, and a label that names it (<c>Consume OrderPlaced → rabbitmq://host/q</c>).
    /// </summary>
    internal static MessageLabelKind ReadTracked(string uri, string? label)
    {
        var kind = Read(Scheme(uri), label);
        return kind == MessageLabelKind.Unknown && label is not null && label.EndsWith("→ " + uri, StringComparison.Ordinal)
            ? Read("masstransit", label)
            : kind;
    }

    /// <summary>
    /// What a label's first word says of itself, the whole word: all a record read back from NDJSON or made from a span has left to say
    /// what it is, since neither can carry how it was logged. Never for a record <c>MessageTracker</c> or a consumer wrote in process,
    /// whose label is its author's words. A word that says nothing is <see cref="MessageLabelKind.Unknown"/>.
    /// </summary>
    internal static MessageLabelKind ReadWord(string? label)
    {
        if (label is null)
            return MessageLabelKind.Unknown;

        var text = label.Trim();
        foreach (var word in (string[])["Consume", "Process", "Deliver"])
            if (Leads(text, word))
                return MessageLabelKind.Delivers;
        foreach (var word in (string[])["Receive", "ReceiveMessage", "ReceiveMessages", "Pull", "Poll", "Peek", "PeekMessages"])
            if (Leads(text, word))
                return MessageLabelKind.Receives;
        return MessageLabelKind.Unknown;
    }

    /// <summary>
    /// The scheme's own tracker logs a delivery from the consumer to the broker, so the consumer is its caller (Pub/Sub's subscriber,
    /// Event Hubs' <c>Process</c>). Kafka's and MassTransit's log it as the broker's arrow into the consumer.
    /// </summary>
    internal static bool DeliveryIsFromTheConsumer(string? scheme) =>
        scheme is not null && Rows.TryGetValue(scheme, out var row) && row.DeliveryIsFromTheConsumer;

    private static bool Leads(string label, string prefix) =>
        label.StartsWith(prefix, StringComparison.Ordinal)
        && (label.Length == prefix.Length || label[prefix.Length] is ' ' or '(' or '[' or '→' or '←' or '\t');

    /// <summary>The URI's scheme, lower case; null for a URI that has none.</summary>
    internal static string? Scheme(string uri)
    {
        var colon = uri.IndexOf("://", StringComparison.Ordinal);
        return colon <= 0 ? null : uri[..colon].ToLowerInvariant();
    }

    /// <summary>
    /// The destination a call's URI names, as its scheme's tracker writes it; null when it names none or only a tracker's
    /// placeholder (<c>unknown</c>), and for a message call recorded as its HTTP request (SQS, SNS, Storage Queues and
    /// EventBridge at Raw), whose URI is the endpoint's: SNS's topic is in the body and a storage queue's path ends in
    /// <c>messages</c>.
    /// </summary>
    internal static string? Destination(string uri)
    {
        var (scheme, authority, segments) = Split(uri);
        if (scheme is "http" or "https")
            return null;
        if (scheme is not null && Rows.TryGetValue(scheme, out var row))
        {
            var found = row.Destination switch
            {
                Place.Authority => authority,
                Place.LastSegment => segments.LastOrDefault(),
                _ => segments.FirstOrDefault()
            };
            return string.IsNullOrEmpty(found) || row.Placeholders.Contains(found, StringComparer.Ordinal) ? null : found;
        }

        var last = segments.LastOrDefault();
        return !string.IsNullOrEmpty(last) ? last : string.IsNullOrEmpty(authority) ? null : authority;
    }

    /// <summary>The address's last segment, where a record a span made holds its destination, whichever scheme it carries.</summary>
    internal static string? LastSegment(string uri)
    {
        var last = Split(uri).Segments.LastOrDefault();
        return string.IsNullOrEmpty(last) ? null : last;
    }

    /// <summary>
    /// The URI is of a scheme of the table and holds no destination where the table says one belongs, or only a tracker's
    /// placeholder: <c>kafka:///</c> at Summarised, <c>sqs:///</c> when the classifier found no queue.
    /// </summary>
    internal static bool IsEmptyDestination(string uri) => HasScheme(Scheme(uri)) && Destination(uri) is null;

    /// <summary>The authority of an authority-placed destination's scheme is the destination, not a host (Service Bus, EventBridge).</summary>
    internal static bool AuthorityIsDestination(string? scheme) =>
        scheme is not null && Rows.TryGetValue(scheme, out var row) && row.Destination == Place.Authority;

    /// <summary>The URI's authority as written, between <c>://</c> and the path, without its user info; null for a URI that has none.</summary>
    internal static string? Authority(string uri)
    {
        // user:password@ says who called, not where. Here and not in Split: a destination's name can hold an "@" (queue://invoices@eu-west).
        var authority = Split(uri).Authority;
        authority = authority[(authority.LastIndexOf('@') + 1)..];
        return authority.Length > 0 ? authority : null;
    }

    private static (string? Scheme, string Authority, string[] Segments) Split(string uri)
    {
        var start = uri.IndexOf("://", StringComparison.Ordinal);
        if (start <= 0)
            return (null, "", Segments(uri));

        var rest = uri[(start + 3)..];
        var end = rest.IndexOfAny(['/', '?', '#']);
        var authority = end < 0 ? rest : rest[..end];
        var path = end < 0 ? "" : rest[end..];
        return (uri[..start].ToLowerInvariant(), authority, Segments(path));
    }

    private static string[] Segments(string path)
    {
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0)
            path = path[..cut];
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries);
    }
}
