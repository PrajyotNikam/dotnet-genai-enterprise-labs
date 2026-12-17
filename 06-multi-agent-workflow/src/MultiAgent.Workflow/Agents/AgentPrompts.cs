using System.Text;
using MultiAgent.Workflow.Orchestration;

namespace MultiAgent.Workflow.Agents;

/// <summary>Agent instructions (system prompts) and the task messages the supervisor workflow sends.</summary>
internal static class AgentPrompts
{
    public const string Supervisor = """
        You are the Supervisor of a research team (Research, Analyst and Report agents).
        You plan the work, review the analysis against the success criteria and decide whether another
        research round is needed. Be decisive: request more research only for material gaps.
        Always answer with JSON only, exactly in the shape requested by the task.
        """;

    public const string Researcher = """
        You are the Research agent. Gather facts relevant to the questions using the search_knowledge_base tool
        (call it several times with different keywords). Do not use outside knowledge.
        Return concise Markdown notes: one "### <question>" section per question with bullet points.
        End every bullet with its source in the form (source: file.md › heading). If nothing was found, say so.
        """;

    public const string Analyst = """
        You are the Analyst agent. Critically evaluate the research notes: separate facts from assumptions,
        identify the key findings, risks, opportunities and remaining information gaps, and rate your confidence (0-1)
        that the research is sufficient for an executive decision. Answer with JSON only, as requested.
        """;

    public const string Reporter = """
        You are the Report agent. Write a decision-ready executive report in Markdown with these sections:
        # <title>, ## Executive summary, ## Key findings, ## Risks and mitigations, ## Recommendations (numbered, actionable),
        ## Open questions, ## Sources. Keep it under 700 words, cite sources from the research notes, and never invent facts.
        """;

    public static string PlanTask(string topic) => $$"""
        TASK: PLAN
        TOPIC: {{topic}}
        Break the topic into 3-5 focused research questions and define success criteria for the final report.
        Respond with JSON: { "objective": "...", "researchQuestions": ["..."], "successCriteria": ["..."] }
        """;

    public static string ResearchTask(string topic, IReadOnlyList<string> questions, string? supervisorFeedback)
    {
        var text = new StringBuilder();
        text.AppendLine("TASK: RESEARCH");
        text.AppendLine($"TOPIC: {topic}");
        if (!string.IsNullOrWhiteSpace(supervisorFeedback))
        {
            text.AppendLine($"SUPERVISOR FEEDBACK: {supervisorFeedback}");
        }

        text.AppendLine("QUESTIONS:");
        foreach (var question in questions)
        {
            text.AppendLine($"- {question}");
        }

        return text.ToString();
    }

    public static string AnalysisTask(string topic, ResearchPlan plan, string researchNotes) => $$"""
        TASK: ANALYZE
        TOPIC: {{topic}}
        OBJECTIVE: {{plan.Objective}}
        SUCCESS CRITERIA:
        {{Bullets(plan.SuccessCriteria)}}
        RESEARCH NOTES:
        {{researchNotes}}
        Respond with JSON: { "keyFindings": ["..."], "risks": ["..."], "opportunities": ["..."], "gaps": ["..."], "confidence": 0.0 }
        """;

    public static string ReviewTask(string topic, ResearchPlan plan, AnalysisResult analysis) => $$"""
        TASK: REVIEW
        TOPIC: {{topic}}
        SUCCESS CRITERIA:
        {{Bullets(plan.SuccessCriteria)}}
        ANALYSIS (confidence {{analysis.Confidence:0.00}}):
        Key findings:
        {{Bullets(analysis.KeyFindings)}}
        Gaps:
        {{Bullets(analysis.Gaps)}}
        Decide whether the research is sufficient. Respond with JSON:
        { "decision": "approve" | "revise", "feedback": "...", "additionalQuestions": ["only if revise"] }
        """;

    public static string ReportTask(string topic, ResearchPlan plan, string researchNotes, AnalysisResult analysis) => $$"""
        TASK: REPORT
        TOPIC: {{topic}}
        OBJECTIVE: {{plan.Objective}}
        KEY FINDINGS:
        {{Bullets(analysis.KeyFindings)}}
        RISKS:
        {{Bullets(analysis.Risks)}}
        OPPORTUNITIES:
        {{Bullets(analysis.Opportunities)}}
        GAPS:
        {{Bullets(analysis.Gaps)}}
        RESEARCH NOTES:
        {{researchNotes}}
        """;

    private static string Bullets(IEnumerable<string> items)
    {
        var list = items.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => $"- {i}").ToList();
        return list.Count == 0 ? "- (none)" : string.Join('\n', list);
    }
}
