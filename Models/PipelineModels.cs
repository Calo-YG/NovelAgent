using System.Collections.Generic;

namespace NovelAgent.Models;

public enum PipelineStage
{
    Idle,
    Architect,
    Writer,
    Validator,
    Auditor,
    Reviser,
    Memory,
    Review,
    Done,
    Failed,
}

public enum RevisionMode
{
    SpotFix,
    Polish,
    Rewrite,
}

public sealed class ValidationIssue
{
    public string Rule { get; set; } = "";
    public AuditSeverity Severity { get; set; } = AuditSeverity.Minor;
    public string Message { get; set; } = "";
    public string? Excerpt { get; set; }
    public int Count { get; set; } = 1;
}

public sealed class ValidationResult
{
    public List<ValidationIssue> Issues { get; set; } = new();
    public int WordCount { get; set; }
    public int ParagraphCount { get; set; }
    public int AiMarkerCount { get; set; }

    public bool HasErrors
    {
        get
        {
            for (int i = 0; i < Issues.Count; i++)
                if (Issues[i].Severity >= AuditSeverity.Major) return true;
            return false;
        }
    }

    public int ErrorCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Issues.Count; i++)
                if (Issues[i].Severity >= AuditSeverity.Major) n++;
            return n;
        }
    }
}

public sealed class PipelineProgress
{
    public PipelineStage Stage { get; set; }
    public string Message { get; set; } = "";
    public int ChapterNumber { get; set; }
    public int Percent { get; set; }
    public string? Detail { get; set; }
}

public enum StreamEventKind
{
    Begin,
    Delta,
    End,
    Thinking,
    Usage,
}

/// <summary>大模型流式输出事件：Begin 开始一次输出，Delta 为增量文本，Thinking 为思考增量，Usage 为用量统计，End 结束本次输出。</summary>
public sealed class StreamEvent
{
    public StreamEventKind Kind { get; set; }
    public string Label { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class RevisionResult
{
    public RevisionMode Mode { get; set; }
    public string OriginalContent { get; set; } = "";
    public string RevisedContent { get; set; } = "";
    public int OriginalMarkers { get; set; }
    public int RevisedMarkers { get; set; }
    public bool Accepted { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class PipelineResult
{
    public bool Success { get; set; }
    public int ChapterNumber { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public ValidationResult? Validation { get; set; }
    public AuditResult? Audit { get; set; }
    public RevisionResult? Revision { get; set; }
    public string? Error { get; set; }
    public bool AwaitingReview { get; set; }
    public List<string> Log { get; set; } = new();
}
