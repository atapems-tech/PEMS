using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PEMS.UI.Rendering;

namespace PEMS.UI.Tests;

/// <summary>The one renderer the tag helper tests build their helpers with (no request, the same registry the app uses).</summary>
internal static class UiTestRenderer
{
    public static readonly IPemsComponentRenderer Instance = new ServiceCollection().AddPemsUi().BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IPemsComponentRenderer>();

    /// <summary>The markup of a component with its options and, for a frame, its content; white space between elements does not show and is left out.</summary>
    public static string Html<TComponent>(object options, string? inner = null) where TComponent : IComponent
    {
        var parameters = new Dictionary<string, object?> { ["Options"] = options };
        if (inner is not null) parameters["ChildContent"] = (RenderFragment)(b => b.AddMarkupContent(0, inner));
        return Regex.Replace(Instance.RenderAsync<TComponent>(parameters).GetAwaiter().GetResult(), @">\s+<", "><").Trim();
    }
}
