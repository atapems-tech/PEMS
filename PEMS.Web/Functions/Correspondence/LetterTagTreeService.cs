using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Correspondence;

public class LetterTagTreeService : ILetterTagTreeService
{
    private readonly PEMSDbContext _ctx;

    public LetterTagTreeService(PEMSDbContext ctx) => _ctx = ctx;

    private async Task<Dictionary<int, TagTreeRules.Node>> NodesAsync()
        => (await _ctx.Tags.AsNoTracking().Select(t => new TagTreeRules.Node(t.TagId, t.ParentTagId, t.OwnerUserId, t.IsActive)).ToListAsync())
            .ToDictionary(n => n.TagId);

    private static bool CanEdit(Tag t, int userId, bool canManageOrganizational) => t.OwnerUserId == userId || (!t.OwnerUserId.HasValue && canManageOrganizational);

    public async Task<CartableOpResult> ApplyAsync(int tagId, IReadOnlyCollection<int> letterIds, bool attach, int userId, bool canViewConfidential)
    {
        var tag = await _ctx.Tags.AsNoTracking().FirstOrDefaultAsync(t => t.TagId == tagId && t.IsActive);
        if (tag == null || !TagTreeRules.IsVisibleTo(tag.OwnerUserId, userId)) return CartableOpResult.Fail("Tag_Err_NotFound");

        var wanted = (letterIds ?? Array.Empty<int>()).Where(x => x > 0).Distinct().Take(200).ToList();
        var visible = await LetterVisibility.ApplyAsync(_ctx, _ctx.Letters.AsNoTracking().Where(l => l.IsActive), canViewConfidential, userId);
        var ids = await visible.Where(l => wanted.Contains(l.LetterId)).Select(l => l.LetterId).ToListAsync();
        if (ids.Count == 0) return CartableOpResult.Fail("Cart_Err_NothingToDo");

        var existing = await _ctx.LetterTags.Where(lt => lt.TagId == tagId && ids.Contains(lt.LetterId)).ToListAsync();
        var changed = 0;
        if (attach)
        {
            foreach (var id in ids.Where(id => existing.All(e => e.LetterId != id)))
            {
                _ctx.LetterTags.Add(new LetterTag { LetterId = id, TagId = tagId, CreatedDate = DateTime.Now });
                changed++;
            }
        }
        else
        {
            _ctx.LetterTags.RemoveRange(existing);
            changed = existing.Count;
        }
        if (changed > 0) await _ctx.SaveChangesAsync();
        return changed == 0 ? CartableOpResult.Fail("Cart_Err_NothingToDo") : CartableOpResult.Ok(changed);
    }
}
