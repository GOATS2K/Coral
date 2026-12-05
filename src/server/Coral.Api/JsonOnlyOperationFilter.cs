using System.Reflection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Coral.Api;

/// <summary>
/// Tidies operations for generated clients:
/// - JSON bodies are listed as application/json only, not also text/json, text/plain and application/*+json.
/// - A request body whose parameter isn't nullable is marked required.
/// </summary>
public class JsonOnlyOperationFilter : IOperationFilter
{
    private static readonly string[] JsonAliases = ["text/json", "text/plain", "application/*+json"];
    private readonly NullabilityInfoContext _nullability = new();

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var response in operation.Responses.Values)
        {
            RemoveAliases(response.Content);
        }

        if (operation.RequestBody == null)
        {
            return;
        }

        RemoveAliases(operation.RequestBody.Content);

        var body = context.ApiDescription.ParameterDescriptions
            .FirstOrDefault(p => p.Source == BindingSource.Body);
        var parameter = (body?.ParameterDescriptor as ControllerParameterDescriptor)?.ParameterInfo;
        if (parameter != null && _nullability.Create(parameter).WriteState != NullabilityState.Nullable)
        {
            operation.RequestBody.Required = true;
        }
    }

    private static void RemoveAliases(IDictionary<string, OpenApiMediaType> content)
    {
        if (!content.ContainsKey("application/json"))
        {
            return;
        }

        foreach (var alias in JsonAliases)
        {
            content.Remove(alias);
        }
    }
}
