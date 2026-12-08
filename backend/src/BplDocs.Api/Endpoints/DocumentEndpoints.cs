namespace BplDocs.Api.Endpoints;

/// Document API entry point. Split by concern to keep files focused:
/// DocumentQueryEndpoints (list/search, detail, activity, my/requests, my/actions) and
/// DocumentCommandEndpoints (register, add version, confirm). Departments and document types lookups live in MeEndpoints.
public static class DocumentEndpoints
{
    public static void MapDocumentEndpoints(this RouteGroupBuilder g)
    {
        g.MapDocumentQueryEndpoints();
        g.MapDocumentCommandEndpoints();
    }
}
