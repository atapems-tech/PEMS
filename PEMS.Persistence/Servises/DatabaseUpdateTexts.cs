using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>What the administrator reads about the state and the update of the database.</summary>
internal static class DatabaseUpdateTexts
{
    public static string NotStarted(string reason) =>
        T("به‌روزرسانی پایگاه داده آغاز نشد، ", "Database update was not started ")
            + T($"چون گرفتن نسخه‌ی پشتیبان ناموفق بود: {reason} ", $"because the pre-update backup failed: {reason} ")
        + T("مشکل پشتیبان‌گیری را برطرف کنید ", "Fix the backup ")
        + T("(دسترسی، Database:BackupDirectory، فضای دیسک)، ", "(permissions, Database:BackupDirectory, disk space) ")
        + T("یا خودتان نسخه‌ی پشتیبان بگیرید ", "or take a backup by hand ")
        + T("و Database:BackupBeforeUpdate=false بگذارید.", "and set Database:BackupBeforeUpdate=false.");

    public static string OutcomeOf(DatabaseUpdateRun run, bool install) => (run.Succeeded, install) switch
    {
        (true, true) => T($"پایگاه داده نصب شد ({run.MigrationsApplied} مهاجرت اجرا شد).", $"Database installed ({run.MigrationsApplied} migrations applied)."),
        (true, false) =>
            T($"پایگاه داده به‌روز شد ({run.MigrationsApplied} مهاجرت اجرا شد).", $"Database updated ({run.MigrationsApplied} migration(s) applied)."),
        (_, true) => T($"نصب پایگاه داده ناموفق بود: {run.Error}", $"Database install failed: {run.Error}"),
        _ => T($"به‌روزرسانی پایگاه داده ناموفق بود: {run.Error}", $"Database update failed: {run.Error}")
    } + (run.BackupFile is null ? "" : T(" نسخه‌ی پشتیبان پیش از به‌روزرسانی: ", " Pre-update backup: ") + run.BackupFile);

    private static string First(IEnumerable<string> migrations) => string.Join(", ", migrations.Take(3));

    public static string Describe(DatabaseUpdateStatusDto s) => s.State switch
    {
        DatabaseSetupState.FirstRun =>
            T("پایگاه داده خالی است. ", "The database is empty. ")
                + T("با اجرا، ساختار آن نصب می‌شود ", "Applying will install the schema ")
                + T($"({s.PendingMigrations.Count} مهاجرت).", $"({s.PendingMigrations.Count} migrations)."),
        DatabaseSetupState.UpdateAvailable =>
            T($"{s.PendingMigrations.Count} به‌روزرسانی در انتظار است. ", $"{s.PendingMigrations.Count} update(s) are pending. ")
                + T("نسخه‌ی پشتیبان بگیرید و سپس اجرا کنید.", "Take a backup, then apply."),
        DatabaseSetupState.UpToDate =>
            T("پایگاه داده با این نسخه‌ی برنامه به‌روز است.", "The database is up to date with this application version."),
        DatabaseSetupState.UnmanagedSchema =>
            T("پایگاه داده جدول دارد ولی تاریخچه‌ی مهاجرت ندارد ", "The database has tables but no migration history ")
                + T("(این برنامه آن را نساخته است). ", "(it was not created by this migrator). ")
            + T("چنین پایگاهی خودکار تغییر نمی‌کند؛ ", "It is never changed automatically; ")
            + T("آن را در یک پایگاه خالی بازیابی کنید یا خط پایه‌ی آن را دستی ثبت کنید.", "restore it into an empty database or baseline it manually."),
        DatabaseSetupState.DatabaseNewerThanApplication when s.IsMixed =>
            T($"پایگاه داده آمیخته است: {s.UnknownMigrations.Count} ", $"The database is mixed: it has {s.UnknownMigrations.Count} ")
                + T("مهاجرت دارد که در این نسخه نیست ", "migration(s) this version does not contain ")
                + T($"({First(s.UnknownMigrations)}) ", $"({First(s.UnknownMigrations)}) ")
            + T($"و {s.PendingMigrations.Count} مهاجرت این نسخه را ندارد ", $"and misses {s.PendingMigrations.Count} of this version ")
            + T($"({First(s.PendingMigrations)}). ", $"({First(s.PendingMigrations)}). ")
            + T("احتمالاً شاخه‌ی دیگری از آن استفاده کرده است. ", "It was probably used by another branch. ")
            + T("برای هر شاخه یک پایگاه جدا به کار ببرید: ", "Use one database per branch: ")
            + T("در env/local.secrets.env نام تازه‌ای برای Database= بگذارید، ", "give this one a new Database= name in env/local.secrets.env, ")
            + T("یا نسخه‌ی پشتیبان پیش از اجرای شاخه‌ی دیگر را بازیابی کنید.", "or restore a backup taken before the other branch ran."),
        DatabaseSetupState.DatabaseNewerThanApplication =>
            T("پایگاه داده مهاجرت‌هایی دارد که در این نسخه‌ی برنامه نیست. ", "The database has migrations this application version does not contain. ")
                + T("نسخه‌ی هماهنگ یا جدیدتر برنامه را نصب کنید.", "Deploy the matching or newer application version."),
        _ => T("وضعیت نامشخص است.", "The state is unknown.")
    };
}
