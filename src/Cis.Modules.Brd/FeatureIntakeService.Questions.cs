using System.Text;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Brd;

public sealed partial class FeatureIntakeService
{
    private sealed record ReviewQuestion(string Id, string Label, string SourceTerms, string BaselineTerms = "");

    private static IReadOnlyList<ReviewQuestion> QuestionsFor(string page) => page switch
    {
        "technical" => [
            new("technical-platform", "Which existing technologies, services and deployment conventions will this feature use?", "technology stack|runtime|hosting|deployment", "stack|runtime|language|framework|hosting|deployment"),
            new("technical-decisions", "Which implementation choices still need to be resolved?", "technical specification|technical design|implementation parameters|outstanding technical|supplier"),
            new("technical-security", "How will identity, tenant isolation and sensitive data be protected?", "security|identity|access control|privacy", "security|identity|access|privacy|trusted.local|application roles"),
            new("technical-operations", "What are the performance, availability, monitoring and recovery requirements?", "performance|availability|reliability|monitoring|observability|disaster|recovery", "performance|availability|reliability|observability|recovery")],
        "architecture" => [
            new("architecture-boundary", "Which components belong to this feature, and what remains in the existing product or external systems?", "system context|platform boundar|responsibilit|out.of.scope|scope exclusion|organisation model", "system context|boundar|container|component"),
            new("architecture-flows", "How will the components interact during the main journeys and failure cases?", "journey|hand.off|handoff|hosted|reconciliation|redirect|webhook", "interaction|integration|flow"),
            new("architecture-views", "Which C4 diagrams need to change, and what must each view show?", "c4|architecture diagram|container diagram|component diagram")],
        "contracts" => [
            new("contracts-interfaces", "Which API, event and webhook contracts are added or changed, and who provides and consumes them?", "api|webhook|event|integration contract", "api|event|contract"),
            new("contracts-data", "Which records, identifiers and data relationships must the dictionaries describe?", "data model|entity|entities|data dictionary|identifiers|snapshots|correlation", "entit|data model|data dictionary"),
            new("contracts-ownership", "Who owns each integration and how are permissions, compatibility and failure handling defined?", "ownership|authoritative|bank.policy|bank.*relationship|access control|reconcil|freshness", "ownership|permission|compatibility|failure")],
        "experience" => [
            new("experience-journeys", "Which public, customer and backoffice journeys change?", "journey|hosted|direct mode|capture|administration|user experience"),
            new("experience-controls", "Which screens, controls, validation messages and empty or failure states are required?", "form|field|validation|duplicate|error|screen|controls"),
            new("experience-baseline", "How will the existing visual direction, responsive behaviour and accessibility requirements apply?", "accessibility|responsive|localisation|browser|hosted", "visual|design tokens|component|responsive|accessibility")],
        "delivery" => [
            new("delivery-ownership", "Which capabilities stay in existing repositories, and what should this feature add or extend?", "authoritative ownership|source ownership|existing capability|existing implementation|responsibilit"),
            new("delivery-stories-foundation", "Foundation — required regardless of release scope", ""),
            new("delivery-stories-mvp", "MVP — required for the first release", ""),
            new("delivery-stories-post-mvp", "Post-MVP — later delivery", ""),
            new("delivery-boundary", "What is included in the first release, and what is explicitly deferred?", "mvp|release|in.scope|out.of.scope|future|exclusion"),
            new("delivery-dependencies", "Which repository work can proceed independently, and which contracts or decisions must come first?", "dependenc|assumption|prerequisite|technical specification"),
            new("delivery-acceptance", "What measurable acceptance checks prove that the feature works?", "acceptance|testing|test scenario|success criteria"),
            new("delivery-rollout", "How will migration, rollout, rollback and operational handover be handled?", "migration|rollout|rollback|deployment|support model|recovery", "migration|rollout|rollback|deployment|recovery")],
        _ => []
    };

    private static IReadOnlyList<CisFeatureWizardField> StructuredFields(WizardState state, string page, PageReview? saved)
    {
        // Older CIS versions recorded one narrative per page. Keep that explicit review
        // valid; never fabricate separate human answers from it or rewrite it on read.
        var legacyNarrative = HasAnswer(saved?.Answers.GetValueOrDefault("summary"))
            && !saved!.Answers.Any(pair => pair.Key != "summary" && HasAnswer(pair.Value));
        var stories = page == "delivery" ? SuggestStories(state.Source) : null;
        var fields = QuestionsFor(page).Select(question => new CisFeatureWizardField(question.Id, question.Label,
            stories?.GetValueOrDefault(question.Id) ?? SuggestAnswer(state, page, question), saved?.Answers.GetValueOrDefault(question.Id), !legacyNarrative)).ToList();
        if (page == "technical" && !legacyNarrative && state.Review.Scope is null)
        {
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                var question = QuestionsFor(page).Single(item => item.Id == field.Id);
                var featureDirection = state.Record.Plan.BacklogItemId is not null
                    ? SourceExcerpt(state.Source, question.SourceTerms) : FeatureTechnicalDirection(state.Source, question.SourceTerms);
                var baselineDirection = BaselineDirection(state, page, question);
                var inherited = state.Baseline is { Active: true } && question.BaselineTerms.Length > 0
                    && featureDirection.Length == 0 && baselineDirection.Text.Length > 0;
                var hasSaved = !string.IsNullOrWhiteSpace(field.Answer);
                fields[i] = field with
                {
                    Answer = hasSaved ? field.Answer : null,
                    SuggestedAnswer = inherited ? "Approved product direction:\n\n" + baselineDirection.Text : field.SuggestedAnswer,
                    Required = !inherited || hasSaved && !HasAnswer(field.Answer),
                    Inherited = inherited && !hasSaved,
                    SourceReferences = inherited && !hasSaved ? baselineDirection.References : [],
                    Label = inherited && !hasSaved ? field.Id switch
                    {
                        "technical-platform" => "Technologies and deployment inherited from the product",
                        "technical-security" => "Security and privacy inherited from the product",
                        _ => "Operations and recovery inherited from the product"
                    } : field.Label
                };
            }
            var decision = fields.FindIndex(field => field.Id == "technical-decisions");
            var decisionSource = FeatureTechnicalDirection(state.Source, QuestionsFor(page)[decision].SourceTerms);
            if (state.Baseline is { Active: true } && decisionSource.Length == 0
                && fields.Where(field => field.Id != "technical-decisions").All(field => !field.Required))
                fields[decision] = fields[decision] with
                {
                    Label = "Feature-specific technical changes or unresolved choices (optional)",
                    Required = !string.IsNullOrWhiteSpace(fields[decision].Answer) && !HasAnswer(fields[decision].Answer)
                };
        }
        fields.Insert(0, new("summary", legacyNarrative ? "Previously reviewed narrative" : "Additional review notes (optional)", "",
            saved?.Answers.GetValueOrDefault("summary"), legacyNarrative));
        return fields;
    }

    private static string SuggestAnswer(WizardState state, string page, ReviewQuestion question)
    {
        var excerpt = SourceExcerpt(state.Source, question.SourceTerms);
        if (UsableDirection(excerpt)) return excerpt;
        if (question.Id == "architecture-views")
            return $"Proposed C4 coverage for {state.Record.Plan.Title}:\n\n"
                + "- System context: show the feature's users, the existing product and external integration partners.\n"
                + "- Containers: show the applications, services and data stores involved, their owners and the links between them.\n"
                + "- Components: show the responsibilities inside the feature's implementation repository and its integration adapters.\n"
                + "- Dynamic views: show the main customer journey, asynchronous handoffs and important failure paths.\n\n"
                + "Identify the existing views to update and any new views needed before implementation.";
        if (state.Review.Scope?.Decision is { } scope)
        {
            var roots = scope.Obligations.Where(item => item.ActivationTrigger is null && item.Pages.Contains(page, StringComparer.Ordinal));
            var material = ScopeClosure(scope, roots).Where(item => item.Stage == "review")
                .Select(item => state.ScopeEvidence.GetValueOrDefault(item.Id)?.Text).OfType<string>();
            return BoundExcerpt(string.Join("\n\n", material), 3000);
        }
        excerpt = BaselineExcerpt(state, page, question);
        if (excerpt.Length > 0) return (state.Baseline is { Active: true } ? "Approved product direction:\n\n" : "Product direction awaiting approval or reconciliation:\n\n") + excerpt;
        // Some BRDs keep delivery/technical parameters as bullets rather than sections.
        // Preserve those actual statements instead of presenting an unrelated section.
        var plainSource = Regex.Replace(state.Source, @"<!--.*?-->", "", RegexOptions.Singleline, TimeSpan.FromSeconds(1));
        var relevantLines = plainSource.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0
            && !line.StartsWith('#') && Regex.IsMatch(line, question.SourceTerms,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))).Take(12).ToArray();
        excerpt = relevantLines.Length > 0 ? BoundExcerpt(string.Join("\n\n", relevantLines), 3000) : "";
        return UsableDirection(excerpt) ? excerpt : "";
    }

    private static bool UsableDirection(string text) => text.Length > 0
        && !Regex.IsMatch(text, @"\b(?:TODO|TBD)\b|to be (?:decided|confirmed|defined)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static string FeatureTechnicalDirection(string source, string terms)
    {
        var excerpt = SourceExcerpt(source, terms);
        if (excerpt.Length > 0 || terms.Length == 0) return excerpt;
        var visible = Regex.Replace(source, @"<!--.*?-->", "", RegexOptions.Singleline, TimeSpan.FromSeconds(1));
        return BoundExcerpt(string.Join("\n", visible.Split('\n').Select(line => line.Trim()).Where(line => !line.StartsWith('#')
            && Regex.IsMatch(line, terms, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))).Take(12)), 3000);
    }

    private static string BaselineExcerpt(WizardState state, string page, ReviewQuestion question)
        => BaselineDirection(state, page, question).Text;

    private sealed record SourceDirection(string Text, IReadOnlyList<string> References);

    private static SourceDirection BaselineDirection(WizardState state, string page, ReviewQuestion question)
    {
        if (question.BaselineTerms.Length == 0) return new("", []);
        var passages = new List<string>();
        var references = new List<string>();
        var documents = ReviewPages.Single(item => item.Id == page).Documents.AsEnumerable();
        if (page == "technical") documents = documents.Append("specs/business-requirements.md");
        foreach (var document in documents.Distinct(StringComparer.Ordinal))
        {
            var path = CisProductDocumentPaths.Resolve(Path.Combine(state.Authority.RepositoryPath, state.Authority.DocumentationRoot), document);
            if (!SafeAbsolutePath(path)) throw new InvalidDataException("The product direction uses an unsafe source path.");
            if (!File.Exists(path)) continue;
            var text = CisReadScope.Read(typeof(FeatureIntakeService), "feature-question-context", path,
                () => CisDocumentText.Read(path, 2_097_152));
            var direction = FullSourceDirection(text, question.BaselineTerms);
            if (!UsableDirection(direction)) continue;
            passages.Add(direction);
            references.Add(Path.GetRelativePath(state.Authority.RepositoryPath, path).Replace('\\', '/') + "@" + Hash(Encoding.UTF8.GetBytes(text)));
        }
        return new(string.Join("\n\n", passages), references);
    }

    // Assess every visible passage. Display excerpts must not decide whether an
    // accepted source resolves a field: their bounds can hide a condition or exception.
    private static string FullSourceDirection(string source, string terms)
    {
        var visible = BrdDocumentLayout.Visible(source);
        var headings = Regex.Matches(visible, @"(?m)^ {0,3}(?<level>#{1,6})\s+(?<title>[^\r\n]+)\r?$",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var ranges = new List<(int Start, int End)>();
        for (var i = 0; i < headings.Count; i++)
        {
            if (!Regex.IsMatch(headings[i].Groups["title"].Value, terms,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))) continue;
            var next = i + 1;
            while (next < headings.Count && headings[next].Groups["level"].Length > headings[i].Groups["level"].Length) next++;
            var end = next < headings.Count ? headings[next].Index : visible.Length;
            if (!string.IsNullOrWhiteSpace(visible[(headings[i].Index + headings[i].Length)..end]))
                ranges.Add((headings[i].Index, end));
        }
        // Keep whole paragraphs/list blocks/table blocks when the relevant fact is
        // outside a recognized section, including adjacent qualifications.
        foreach (Match paragraph in Regex.Matches(visible, @"[^\r\n]+(?:\r?\n(?![ \t]*\r?$)[^\r\n]+)*",
            RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
        {
            if (ranges.Any(range => paragraph.Index >= range.Start && paragraph.Index < range.End)) continue;
            var qualifiedPrevious = BrdRequirementReader.ContinuesPreviousDirection(paragraph.Value)
                && ranges.Any(range => range.End <= paragraph.Index
                    && string.IsNullOrWhiteSpace(visible[range.End..paragraph.Index]));
            if ((qualifiedPrevious || Regex.IsMatch(paragraph.Value, terms, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                && paragraph.Value.Split('\n').Any(line => !line.TrimStart().StartsWith('#') && !string.IsNullOrWhiteSpace(line)))
                ranges.Add((paragraph.Index, paragraph.Index + paragraph.Length));
        }
        var merged = new List<(int Start, int End)>();
        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            else merged.Add(range);
        }
        return string.Join("\n\n", merged.Select(range => visible[range.Start..range.End].Trim()));
    }
}
