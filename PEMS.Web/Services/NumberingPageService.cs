using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

public sealed class NumberingPageService(INumberingSchemeService schemes) : INumberingPageService
{
    private static string T(string fa, string en) => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    public async Task<List<NumberingSchemeView>> SchemesAsync() => (await schemes.GetAllAsync()).ToList();

    public async Task<List<NumberingSchemeFormRowDto>> SchemeOfAsync(string documentType)
    {
        var s = (await schemes.GetAllAsync()).FirstOrDefault(x => x.DocumentType == documentType);
        return s == null ? [] : [new NumberingSchemeFormRowDto { DocumentType = s.DocumentType, Pattern = s.Pattern, PadWidth = s.PadWidth, Calendar = s.Calendar, ResetPeriod = s.ResetPeriod, IsActive = s.IsActive, AllowManualEntry = s.AllowManualEntry }];
    }

    public async Task<NumberingActionResult> SaveAsync(NumberingSchemeInput input)
    {
        var error = await schemes.SaveAsync(input);
        return error == null ? new NumberingActionResult(true, "Num_Saved") : new NumberingActionResult(false, error);
    }

    public Task<List<NumberingPreviewRowDto>> PreviewAsync(string documentType, string pattern, int padWidth, string calendar, string resetPeriod)
    {
        var (number, error) = schemes.Preview(new NumberingSchemeInput(documentType, pattern, padWidth, calendar, resetPeriod, true, false, null), new NumberingContext("PRJ", "MEC"));
        return Task.FromResult(new List<NumberingPreviewRowDto> { new() { DocumentType = documentType, Pattern = pattern, PadWidth = padWidth, Calendar = calendar, ResetPeriod = resetPeriod, Number = number, Error = error } });
    }
}
