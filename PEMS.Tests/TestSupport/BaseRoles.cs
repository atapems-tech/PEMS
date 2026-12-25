using System.Text.Json.Nodes;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1151: the base roles as they ship (the permission set platform-roles, in place of the C# role catalogue), and the names the tests ask for.</summary>
public static class BaseRoles
{
    public const string Set = "platform-roles";
    public const string WarehouseManager = "WH.Manager";
    public const string WarehouseStorekeeper = "WH.Storekeeper";
    public const string ProcurementBuyer = "PRC.Buyer";
    public const string ProcurementManager = "PRC.Manager";

    public static IReadOnlyList<JsonObject> All { get; } = ShippedDefinitions.Payload("permission-set", Set)["roles"]!.AsArray().Select(r => r!.AsObject()).ToList();
    public static IReadOnlyList<string> Names { get; } = All.Select(r => (string)r["name"]!).ToList();
    /// <summary>The twelve the platform's code names (<c>SystemRoles</c>); the others belong to a department and have its prefix.</summary>
    public static IReadOnlyList<string> OfPlatform { get; } = Names.Where(n => !n.Contains('.')).ToList();

    /// <summary>Makes the base roles as an install does; returns what it told.</summary>
    public static Task<IReadOnlyList<string>> ApplyAsync(PEMSDbContext db) => ShippedPermissionSets.ApplyAsync(db, Set);
}
