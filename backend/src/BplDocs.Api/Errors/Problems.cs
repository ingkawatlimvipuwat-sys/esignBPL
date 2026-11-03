namespace BplDocs.Api.Errors;

public static class Problems
{
    /// Identical for "does not exist" and "not allowed" to prevent enumeration (handoff §9).
    public static IResult DocumentNotFound() => Results.Problem(statusCode: 404, type: "not_found", title: "Document not found.");
    public static IResult Forbidden(string type) => Results.Problem(statusCode: 403, type: type, title: "Not permitted.");
    public static IResult Conflict(string type, string title) => Results.Problem(statusCode: 409, type: type, title: title);
    public static IResult Invalid(string type, string title) => Results.Problem(statusCode: 422, type: type, title: title);
    public static IResult BadRequest(string type, string title) => Results.Problem(statusCode: 400, type: type, title: title);

    /// 422 with an `errors` dictionary: field name (camelCase) to stable error codes.
    public static IResult Validation(params (string Field, string Code)[] errors) =>
        Results.Problem(statusCode: 422, type: "validation_error", title: "One or more fields are invalid.",
            extensions: new Dictionary<string, object?>
            {
                ["errors"] = errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Code).Distinct().ToArray()),
            });
}
