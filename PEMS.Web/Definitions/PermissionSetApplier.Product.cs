using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

public static partial class PermissionSetApplier
{
    /// <summary>The grants the product gave, remembered by role and permission like a row of a shipped list, so the next version can take one back that nobody
    /// changed.</summary>
    private sealed class ProductGrants(PEMSDbContext db, Dictionary<string, ReferenceDataRowState> states)
    {
        private const string List = "role-rights";
        private readonly HashSet<string> _given = new(StringComparer.Ordinal);

        public static async Task<ProductGrants> ReadAsync(PEMSDbContext db, CancellationToken ct)
            => new(db, (await db.ReferenceDataRowStates.Where(s => s.ListKey == List).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal));

        /// <summary>The version gives this right; one the administrator switched off is not the product's.</summary>
        public void Given(int role, int permission, bool active)
        {
            if (_given.Add($"{role}:{permission}") && active && !states.ContainsKey($"{role}:{permission}"))
                ReferenceDataApplier.Remember(db, states, List, new($"{role}:{permission}", DataOwners.Platform, new Dictionary<string, string?>()));
        }

        /// <summary>Switches off what the product gave and no longer gives, among the permissions <paramref name="spoken"/>. Returns how many.</summary>
        public int TakeBack(IReadOnlyDictionary<(int Role, int Permission), RolePermissionGrant> stored, IReadOnlySet<int> spoken)
        {
            var ended = 0;
            foreach (var (id, grant) in stored)
            {
                var key = $"{id.Role}:{id.Permission}";
                if (!spoken.Contains(id.Permission) || _given.Contains(key) || !states.TryGetValue(key, out var state)) continue;
                if (grant.IsActive) { grant.IsActive = false; ended++; }
                db.ReferenceDataRowStates.Remove(state);
            }
            return ended;
        }
    }
}
