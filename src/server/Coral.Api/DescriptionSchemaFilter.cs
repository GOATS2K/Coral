using System.ComponentModel;
using System.Reflection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Coral.Api;

/// <summary>
/// Writes a type's [Description] into its schema. Swashbuckle writes it for properties only, and a property that is a
/// $ref (an object) can't have one in OpenAPI 3.0, so the type says it.
/// </summary>
public class DescriptionSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema.Description == null && context.Type.GetCustomAttribute<DescriptionAttribute>() is { } description)
            schema.Description = description.Description;
    }
}
