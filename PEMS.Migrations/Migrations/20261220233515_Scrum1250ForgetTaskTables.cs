using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250ForgetTaskTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (wave 2f, forget entity): the task space tables Sprints, WorkItemTypes, WorkItemStatuses, WorkItemStatusTransitions, WorkItemComments and WorkItemLinks are
            // adopted by name from the definitions (models tasks.sprint, tasks.type, tasks.status, tasks.transition, tasks.comment, tasks.link: adopt.table), so their entity classes
            // left the EF model. The tables, their rows, their indexes and their foreign keys stay as they are: this migration only moves the model snapshot and makes no change in the
            // database (the scaffolded drops were removed on purpose). A later migration never touches them either.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // nothing to undo: Up changed nothing in the database
        }
    }
}
