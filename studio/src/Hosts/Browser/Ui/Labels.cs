using AakStudio.Reports.Features.ReportBrowsing;
using AakStudio.Reports.Features.ReportComparison;
using NetWasm.UI.Reactive;

namespace AakStudio.Browser.Ui;

/// <summary>
/// The page's words in Spanish and English. Rule identifiers, statuses, scopes, messages and evidence come from AAK and are
/// never translated. Reading <see cref="T"/> inside a reactive text makes it follow the language.
/// </summary>
internal sealed class Labels(string language)
{
    public Signal<string> Language { get; } = new(language == "es" ? "es" : "en");

    public bool Spanish => Language.Value == "es";

    public string T(string es, string en) => Spanish ? es : en;

    public string Describe(ReportReadError error)
    {
        const string Generate = "aak validate --format json";
        return error.Problem switch
        {
            ReportProblem.Empty => T($"El archivo está vacío. Elige el JSON que escribe `{Generate}`.", $"The file is empty. Choose the JSON written by `{Generate}`."),
            ReportProblem.InvalidJson => T($"El archivo no es JSON válido ({error.Subject}). Elige el JSON que escribe `{Generate}`.", $"The file is not valid JSON ({error.Subject}). Choose the JSON written by `{Generate}`."),
            ReportProblem.NotAReport => T($"Este archivo no es un informe de validación de AAK. Elige el JSON que escribe `{Generate}`.", $"This file is not an AAK validation report. Choose the JSON written by `{Generate}`."),
            ReportProblem.MissingField => T($"Al informe le falta `{error.Subject}`. Vuelve a generarlo con el `aak` instalado.", $"The report has no `{error.Subject}`. Generate it again with the installed `aak`."),
            ReportProblem.InvalidSummaryCount => T($"El resumen del informe no tiene un recuento `{error.Subject}` válido. Esta versión de AAK Studio no puede leerlo.", $"The report summary has no valid `{error.Subject}` count. This version of AAK Studio cannot read it."),
            ReportProblem.MissingResults => T("Al informe le faltan los `results`. Vuelve a generarlo con el `aak` instalado.", "The report has no `results`. Generate it again with the installed `aak`."),
            ReportProblem.InvalidResult => T($"El resultado {error.Position} no es un objeto. Esta versión de AAK Studio no puede leer el informe.", $"Result {error.Position} is not an object. This version of AAK Studio cannot read the report."),
            ReportProblem.UnknownStatus => T($"El resultado {error.Position} tiene un estado desconocido `{error.Subject}`. Esta versión de AAK Studio no puede leer el informe.", $"Result {error.Position} has an unknown status `{error.Subject}`. This version of AAK Studio cannot read the report."),
            ReportProblem.IncompleteResult => T($"Al resultado {error.Position} le falta la regla, el ámbito o el mensaje. Vuelve a generar el informe con el `aak` instalado.", $"Result {error.Position} has no rule, scope or message. Generate the report again with the installed `aak`."),
            ReportProblem.SummaryMismatch => T($"El resumen del informe dice {error.Declared} {error.Subject}, pero sus resultados contienen {error.Found}. El archivo se modificó o está truncado.", $"The report summary says {error.Declared} {error.Subject} but its results contain {error.Found}. The file was modified or truncated."),
            _ => error.Problem.ToString(),
        };
    }

    public string Change(FindingChange change) => change switch
    {
        FindingChange.Uncertain => T("Incierto", "Uncertain"),
        FindingChange.StatusChanged => T("Cambió de estado", "Status changed"),
        FindingChange.Appeared => T("Nuevo", "Appeared"),
        FindingChange.Disappeared => T("Ya no aparece", "Disappeared"),
        FindingChange.Unchanged => T("Sin cambios", "Unchanged"),
        _ => change.ToString(),
    };

    public string Match(MatchKind match) => match switch
    {
        MatchKind.ExactFingerprint => T("Huella exacta", "Exact fingerprint"),
        MatchKind.RuleAndScope => T("Regla y ámbito", "Rule and scope"),
        MatchKind.Uncertain => T("Sin certeza", "Not certain"),
        MatchKind.None => T("Solo en un informe", "One report only"),
        _ => match.ToString(),
    };
}
