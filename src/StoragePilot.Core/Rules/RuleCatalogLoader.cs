using System.Text.Json;
using System.Text.Json.Nodes;
using StoragePilot.Core.Json;
using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Rules;

/// <summary>Loads and validates the embedded rules.json catalog (§12.3). A broken catalog throws
/// RuleCatalogException; the app shows a fatal dialog for it. It is never worked around at runtime.</summary>
public static class RuleCatalogLoader
{
    private const string ResourceName = "StoragePilot.Core.Rules.rules.json";

    /// <summary>Reads the embedded resource and validates it with SystemKnownPaths and a silent logger.</summary>
    public static RuleCatalog Load() =>
        LoadFromJson(ReadEmbeddedJson(), new SystemKnownPaths(Serilog.Core.Logger.None));

    /// <summary>The testable core of Load: parse, validate, then build the immutable catalog.</summary>
    internal static RuleCatalog LoadFromJson(string json, IKnownPaths paths)
    {
        RuleCatalogDocument document = ParseDocument(json);
        IReadOnlyList<string> errors = RuleCatalogValidator.Validate(document, paths);
        if (errors.Count > 0)
        {
            throw new RuleCatalogException(errors);
        }

        return new RuleCatalog(document.Rules);
    }

    /// <summary>Returns the text of the embedded rules.json. A missing resource is a packaging bug.</summary>
    internal static string ReadEmbeddedJson()
    {
        using Stream stream = typeof(RuleCatalogLoader).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing. This is a packaging bug.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Deserializes with source generation only (§12.2) and checks the schema version.</summary>
    internal static RuleCatalogDocument ParseDocument(string json)
    {
        RuleCatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(ApplyJsonDefaults(json), StoragePilotJsonContext.Default.RuleCatalogDocument);
        }
        catch (JsonException ex)
        {
            throw new RuleCatalogException([$"rules.json could not be read: {ex.Message}"]);
        }

        if (document is null)
        {
            throw new RuleCatalogException(["rules.json is empty."]);
        }

        if (document.SchemaVersion != 1)
        {
            throw new RuleCatalogException([$"rules.json schemaVersion {document.SchemaVersion} is not supported. Expected 1."]);
        }

        return document;
    }

    /// <summary>
    /// Source-generated deserialization did not run the property initializers of the rule records for members that
    /// are missing from the JSON (observed: Recurse came back false, Include and Preconditions came back null).
    /// Members whose CLR default already equals the spec default need nothing. The members below need the spec default
    /// written into the JSON tree first (§12.2): recurse = true, include = ["*"], and empty lists and objects.
    /// The catalog text is not changed; only missing keys are added.
    /// </summary>
    private static string ApplyJsonDefaults(string json)
    {
        JsonNode? root = JsonNode.Parse(json, null, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        if (root?["rules"] is not JsonArray rules)
        {
            return json;
        }

        foreach (JsonNode? ruleNode in rules)
        {
            if (ruleNode is not JsonObject rule)
            {
                continue;
            }

            SetIfMissing(rule, "requiresSignals", () => new JsonArray());
            SetIfMissing(rule, "targets", () => new JsonArray());
            SetIfMissing(rule, "preconditions", () => new JsonObject());

            if (rule["action"] is JsonObject action)
            {
                SetIfMissing(action, "parameters", () => new JsonObject());
            }

            if (rule["preconditions"] is JsonObject preconditions)
            {
                SetIfMissing(preconditions, "processesNotRunning", () => new JsonArray());
            }

            if (rule["targets"] is not JsonArray targets)
            {
                continue;
            }

            foreach (JsonNode? targetNode in targets)
            {
                if (targetNode is not JsonObject target)
                {
                    continue;
                }

                SetIfMissing(target, "recurse", () => JsonValue.Create(true));
                SetIfMissing(target, "include", () => new JsonArray(JsonValue.Create("*")));
                SetIfMissing(target, "exclude", () => new JsonArray());
                SetIfMissing(target, "excludeFolders", () => new JsonArray());
            }
        }

        return root.ToJsonString();
    }

    private static void SetIfMissing(JsonObject obj, string name, Func<JsonNode?> makeDefault)
    {
        if (!obj.ContainsKey(name))
        {
            obj[name] = makeDefault();
        }
    }
}
