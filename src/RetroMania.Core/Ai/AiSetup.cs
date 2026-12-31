using Mania.Common.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Security;

namespace RetroMania.Core.Ai;

/// <summary>
/// The AI engine and each service's key, model and address. They are shared with the other Mania programs; what
/// Retro Mania's own library held before that is brought in once. While the shared settings can't be used, Retro
/// Mania goes by its own.
/// </summary>
public sealed class AiSetup
{
    /// <summary>Retro Mania's id in the Mania suite.</summary>
    public const string Program = "retro-mania";

    private readonly LibraryDatabase _db;
    private readonly AiSettings _shared;

    public AiSetup(LibraryDatabase db, AiSettings shared)
    {
        _db = db;
        _shared = shared;
        if (!shared.Ready)
            shared.Import(IsEngine(Own("lists.ai")) ? Own("lists.ai") : null,
                AiService.All.Select(s => s.Id).Append("claude").Append("ollama").ToDictionary(id => id, id => new AiServiceSetup(
                    OwnKey(id), Own($"lists.{id}.model"), id == AiService.Custom ? Own("lists.custom.url") : null, Own($"ai.assist.model.{id}"))));
    }

    public static bool IsEngine(string? id) => id is "ollama" or "claude" || AiService.Find(id) is not null;

    /// <summary>The engine chosen, or Ollama until one is.</summary>
    public string Engine
    {
        get => (_shared.Ready ? _shared.Engine : Own("lists.ai")) is { } id && IsEngine(id) ? id : "ollama";
        set
        {
            // Ollama because nothing was chosen isn't a choice to pass on to the other programs.
            if (value != Engine && !(_shared.Ready && _shared.SetEngine(value)))
                _db.SetSetting("lists.ai", value);
        }
    }

    public string? Key(string service) => _shared.Ready ? _shared.Key(service) : OwnKey(service);

    /// <summary>Stores a key encrypted for this Windows user. The library's own copy of it goes, so a key taken out is gone.</summary>
    public void SetKey(string service, string? key) =>
        _db.SetSetting($"lists.{service}.key", _shared.Ready && _shared.SetKey(service, key) ? null : SecretStore.Protect(Blank(key)));

    public string? Model(string service) => _shared.Ready ? _shared.Model(service) : Own($"lists.{service}.model");

    public void SetModel(string service, string? model)
    {
        if (!(_shared.Ready && _shared.SetModel(service, model)))
            _db.SetSetting($"lists.{service}.model", Blank(model));
    }

    /// <summary>The address of the user's own choice of service.</summary>
    public string? CustomUrl
    {
        get => _shared.Ready ? _shared.Address(AiService.Custom) : Own("lists.custom.url");
        set
        {
            if (!(_shared.Ready && _shared.SetAddress(AiService.Custom, value)))
                _db.SetSetting("lists.custom.url", Blank(value));
        }
    }

    /// <summary>The picture model, where the user changed it from the usual one.</summary>
    public string? ImageModel(string service) => _shared.Ready ? _shared.ImageModel(service) : Own($"ai.assist.model.{service}");

    public void SetImageModel(string service, string? model)
    {
        if (!(_shared.Ready && _shared.SetImageModel(service, model)))
            _db.SetSetting($"ai.assist.model.{service}", Blank(model));
    }

    private string? Own(string setting) => Blank(_db.GetSetting(setting));

    private string? OwnKey(string service) => Blank(SecretStore.Unprotect(_db.GetSetting($"lists.{service}.key")));

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
