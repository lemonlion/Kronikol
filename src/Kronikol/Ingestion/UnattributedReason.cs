namespace Kronikol.Ingestion;

/// <summary>
/// Why the ingest could not give an interaction to one test. When a call was made, and who claimed it, is the call's: a response
/// has its request's, however late it came, and only a response whose request is not in the capture is judged by its own time.
/// </summary>
public enum UnattributedReason
{
    /// <summary>
    /// No test was running when the call was made: before the first test began, between two tests or two attempts of one, or after
    /// the last had ended. That is asked first, so it is so whatever test the interaction names and whoever claims its answer. Where
    /// no other test ran beside it, a call a test made after its own <c>end</c> record is one of these, and so is one made after the
    /// last record of a test that never reported its end. With no tests records, or none with a <c>start</c> and a time, every call
    /// that has a time is.
    /// </summary>
    OutsideAnyTest,

    /// <summary>
    /// Two or more running tests claimed the call's data (<see cref="IngestRequest.AttributeByClaims"/>), so it is taken for a
    /// test's own call, and nothing says which test's.
    /// </summary>
    Contested,

    /// <summary>
    /// One or more tests were running and nothing said whose the call is: several, under
    /// <see cref="WindowAttributionMode.ExclusiveOnly"/>, or any number with <see cref="IngestRequest.AttributeByTestWindow"/>
    /// off. It may be a test's, or a background job's or a health probe's that ran beside them.
    /// </summary>
    DuringTests,

    /// <summary>
    /// It names a test that the tests records do not hold, and was made while one of theirs was running, or nothing says when. A
    /// span tap names one so wherever a span is of no test, as it writes the trace id. Asked about only with
    /// <see cref="IngestRequest.FoldUnknownTestsInto"/>.
    /// </summary>
    UnknownTest,

    /// <summary>Its call has no timestamp, so nothing says when it was made, and no two tests claimed it.</summary>
    NoTimestamp,
}
