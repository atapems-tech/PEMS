using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scrum1250ForgetMeetingAndTaskItemTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SCRUM-1250 (wave 2g, Task Manager): the tables TaskItems, WorkSpaces, WorkSpaceMembers, WorkItemWatchers, Meetings and MeetingAttendees are adopted by name from the definitions
            // (models tasks.item, tasks.work-space, tasks.member, tasks.watcher, tasks.meeting, tasks.attendee: adopt.table), so their entity classes left the EF model. The tables, their rows,
            // their indexes and their foreign keys stay as they are: this migration only moves the model snapshot and makes no change in the database (the scaffolded drops were removed on
            // purpose). A later migration never touches them either.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // nothing to undo: Up changed nothing in the database
        }
    }
}
