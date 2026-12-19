using PEMS.Application.DTOs;
using PEMS.Application.Uploads;

namespace PEMS.Web.Helpers;

/// <summary>SCRUM-531: the storage folder of an upload kind of a VDR submission (the Files list itself is the source vdr-files).</summary>
public static class VdrFiles
{
    /// <summary>SCRUM-531: the storage folder under vdr/ for an upload kind; null for an unknown kind.</summary>
    public static string? FolderOf(string? kind) => kind switch
    {
        "Main" => "documents",
        "CommentSheet" => "comment-sheets",
        "ReplySheet" => "reply-sheets",
        _ => null
    };
}
