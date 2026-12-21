using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250ForgetHelpTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (wave 2f, Help): the Help tables (HelpArticles, HelpArticleTranslations, HelpRelatedArticles, HelpStandardReferences, HelpVisuals, HelpCategories) are adopted by
            // name from the definitions (models help.article, help.category, help.visual: adopt.table), so their entity classes left the EF model. The tables, rows, indexes and foreign
            // keys stay as they are: this migration only moves the model snapshot and changes nothing in the database (the scaffolded drops were removed on purpose).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // nothing to undo: Up changed nothing in the database
        }
    }
}
