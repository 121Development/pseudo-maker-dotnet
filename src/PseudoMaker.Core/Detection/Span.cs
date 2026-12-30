namespace PseudoMaker.Core.Detection;

/// <summary>A detected entity. Offsets are UTF-16 indexes into the paragraph text.</summary>
/// <param name="Source">"regex" (checksum/ID rules, always win overlaps), "pattern" (name
/// patterns and lists, compete with models by length) or "ner" (a model).</param>
public sealed record Span(int Start, int End, string Type, string Value, double Confidence = 1.0, string Source = "regex")
{
    public int Length => End - Start;
    public bool Overlaps(Span o) => Start < o.End && o.Start < End;
}

/// <summary>A possible entity the pipeline did NOT replace (shown as "ambiguous" in the UI).</summary>
public sealed record Candidate(int Start, int End, string Type, string Value, double Score, string Reason);

public interface IRecognizer
{
    IEnumerable<Span> Find(string text);
}

/// <summary>A rule that also has findings too weak to replace. They are suggested to the user.</summary>
public interface ICandidateRecognizer
{
    IEnumerable<Candidate> Candidates(string text);
}
