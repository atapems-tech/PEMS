using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-1250 (ERP round 1): what is left of the vendor service. The vendor list, head, form, risk and qualification run on definitions (the entity sources and actions of the vendor
/// pages, the models core.vendor and core.vendor-qualification); only the find-or-create by name that the import code of other modules calls inside its own unit of work stays.
/// </summary>
public class VendorService : IVendorService
{
    private readonly PEMSDbContext _context;

    public VendorService(PEMSDbContext context)
    {
        _context = context;
    }

    public async Task<int> FindOrCreateByNameAsync(string name)
    {
        var trimmed = name.Trim();

        var existing = await _context.Vendors
            .FirstOrDefaultAsync(x => x.Name.ToLower() == trimmed.ToLower());

        if (existing != null)
            return existing.VendorId;

        var vendor = new Vendor
        {
            Name = trimmed,
            RiskLevel = "Unknown",
            IsActive = true,
            CreatedDate = DateTime.Now
        };

        await _context.Vendors.AddAsync(vendor);
        await _context.SaveChangesAsync();

        return vendor.VendorId;
    }
}
