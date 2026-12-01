using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EmCoreInventory.Api.Auth;
using EmCoreInventory.Api.Common;

namespace EmCoreInventory.Api.Onboarding;

internal sealed record Confirmation(string UserId, string Name, string At);
internal sealed record PilotContainer(string Id, string Location, string Name);
internal sealed record CrewHandoff(string Scope, PilotContainer[] Containers, string Cutover, string Contact, string Downtime);
internal sealed class PilotStep
{
    public Dictionary<string, string> Fields { get; init; } = [];
    public string[] ContainerIds { get; init; } = [];
    public Confirmation? Confirmation { get; set; }
}

internal sealed class PilotRecord
{
    // Order is also the confirmation order. All listed fields are required to confirm.
    private static readonly Dictionary<string, string[]> Requirements = new()
    {
        ["scope"] = ["scope", "owner", "approver", "source"],
        ["people"] = ["coverage"],
        ["storage"] = [],
        ["formulary"] = ["reviewer"],
        ["stock"] = ["counter", "checker", "countTime", "reconciliation"],
        ["rehearsal"] = ["reviewer", "contact", "downtime"],
        ["launch"] = ["cutover"]
    };

    public int Version { get; init; } = 1;
    public int Revision { get; set; } = 1;
    public Dictionary<string, PilotStep> Steps { get; init; } = [];
    public CrewHandoff? Handoff { get; private set; }

    [JsonConstructor]
    public PilotRecord(CrewHandoff? handoff = null) => Handoff = handoff;

    public static string Start() => Body.Encode(new PilotRecord());
    public static PilotRecord? Read(string? json) => json is null ? null :
        JsonSerializer.Deserialize<PilotRecord>(json, Body.Options);

    [JsonIgnore]
    public string[] SelectedContainers => Steps.TryGetValue("storage", out var storage) ? storage.ContainerIds : [];

    public void Update(PilotWrite request, UserContext user, PilotContainer[] boxes, bool hasOpenDiscrepancies)
    {
        if (Handoff is not null) throw new ApiException(409, "This launch record has already been published.");
        if (request.Step is not { } key || !Requirements.TryGetValue(key, out var required) ||
            request.Action is not ("save" or "confirm" or "publish") ||
            request.Action == "publish" && key != "launch" || request.Action == "confirm" && key == "launch")
            throw new ApiException(400, "Choose a valid step and action.");

        var fields = new Dictionary<string, string>();
        foreach (var (name, value) in request.Fields ?? [])
        {
            if ((!required.Contains(name) && name != "notes") || value is null || value.Length > 2000 || value.Contains('\0'))
                throw new ApiException(400, "Check the setup fields. Each entry can contain up to 2,000 characters.");
            if (value.Trim().Length > 0) fields[name] = value.Trim();
        }
        foreach (var name in new[] { "countTime", "cutover" })
            if (fields.TryGetValue(name, out var date))
            {
                if (!DateTimeOffset.TryParseExact(date, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out _))
                    throw new ApiException(400, "Enter a valid date and time.");
            }

        if (fields.TryGetValue("reconciliation", out var status) && status is not ("open" or "resolved"))
            throw new ApiException(400, "Choose a count status.");

        var ids = (request.ContainerIds ?? []).Distinct().Order(StringComparer.Ordinal).ToArray();
        if (ids.Length > 0 && (key != "storage" || ids.Except(boxes.Select(b => b.Id)).Any()))
            throw new ApiException(400, "Choose containers available to you in this company.");

        var previous = Steps.GetValueOrDefault(key);
        var changed = previous is null || !ids.SequenceEqual(previous.ContainerIds) ||
            fields.Count != previous.Fields.Count || fields.Except(previous.Fields).Any();
        if (!changed && request.Action == "save") return;
        if (changed)
        {
            Steps[key] = new PilotStep { Fields = fields, ContainerIds = ids };
            // Changing the pilot or its containers changes what was reviewed in the later steps.
            if ((key == "scope" && previous?.Fields.GetValueOrDefault("scope") != fields.GetValueOrDefault("scope")) ||
                (key == "storage" && !(previous?.ContainerIds ?? []).SequenceEqual(ids)))
                foreach (var later in Requirements.Keys.SkipWhile(k => k != key).Skip(1))
                    if (Steps.TryGetValue(later, out var step)) step.Confirmation = null;
        }
        if (request.Action != "save")
        {
            if (Requirements.Keys.TakeWhile(k => k != key).Any(k => Steps.GetValueOrDefault(k)?.Confirmation is null))
                throw new ApiException(400, "Confirm the preceding steps first.");
            if (required.Any(field => !fields.ContainsKey(field)) || key == "storage" && ids.Length == 0)
                throw new ApiException(400, "Complete the required fields and select any pilot containers before confirming.");
            if (key is "stock" or "launch" && (hasOpenDiscrepancies ||
                Steps["stock"].Fields.GetValueOrDefault("reconciliation") != "resolved"))
                throw new ApiException(409, "Opening stock still needs reconciliation. Resolve the mismatches in the pilot containers.");
            Steps[key].Confirmation ??= new(user.Id, user.Actor, Body.Now());
            if (request.Action == "publish")
            {
                var containers = boxes.Where(b => SelectedContainers.Contains(b.Id)).ToArray();
                if (containers.Length != SelectedContainers.Length || request.PreviewContainers is null ||
                    !containers.SequenceEqual(request.PreviewContainers))
                    throw new ApiException(409, "The pilot containers changed. Reload and review the handoff before publishing.");
                Handoff = new(Steps["scope"].Fields["scope"], containers, fields["cutover"],
                    Steps["rehearsal"].Fields["contact"], Steps["rehearsal"].Fields["downtime"]);
            }
        }
        Revision++;
    }
}

internal sealed record PilotWrite(string CompanyId, int ExpectedRevision, string Action, string? Step = null,
    Dictionary<string, string>? Fields = null, string[]? ContainerIds = null, PilotContainer[]? PreviewContainers = null);
