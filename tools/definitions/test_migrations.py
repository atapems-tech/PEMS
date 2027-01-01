"""What migrations.py asks of a change, on the words of git."""
import json
import unittest

import migrations as m

TABLE, FILE = m.TABLES + "20270301120000_Shop.cs", m.DEFINITIONS + "20270301130000_shop.json"


class MigrationsTests(unittest.TestCase):
    def test_a_migration_that_is_there_is_never_changed_or_taken_away(self):
        self.assertEqual(2, len(m.not_kept(f"M\t{TABLE}\nD\t{FILE}\n", "main")))
        self.assertIn("taken away", m.not_kept(f"D\t{FILE}", "main")[0])

    def test_a_new_one_and_what_only_helps_may_change(self):
        helpers = f"M\t{TABLE.replace('.cs', '.Designer.cs')}\nM\t{m.TABLES}PEMSDbContextModelSnapshot.cs\nM\t{m.DEFINITIONS}README.md"
        self.assertEqual([], m.not_kept(f"A\t{TABLE}\nA\t{FILE}\n{helpers}", "main"))

    def test_a_loss_of_the_tables_is_seen(self):
        for code in ('b.DropTable(name: "Shop");', 'b.DropColumn(name: "Size", table: "Shop");', 'b.DeleteData(table: "Shop");', 'b.Sql("DROP TABLE [dbo].[Shop];");',
                     'b.Sql("DELETE FROM Shop WHERE Id = 1");', 'b.Sql("DELETE s FROM Shop s");', 'b.Sql("TRUNCATE TABLE Shop");', 'b.Sql("UPDATE Shop SET Size = 1;");',
                     'b.AlterColumn<string>(name: "A", maxLength: 10, nullable: true, oldMaxLength: 20, oldNullable: true);',
                     'b.AlterColumn<int>(name: "A", type: "int", nullable: false, oldType: "int", oldNullable: true);',
                     'b.AlterColumn<decimal>(name: "A", type: "decimal(9,2)", oldType: "decimal(18,2)");', 'b.AddColumn<int>(name: "A", table: "Shop", type: "int", nullable: false);'):
            self.assertEqual(1, len(m.table_loss(code)), code)

    def test_what_loses_nothing_passes(self):
        for code in ('b.AddColumn<int>(name: "A", nullable: false, defaultValue: 0);', 'b.AddColumn<int>(name: "A", nullable: true);', 'b.Sql("UPDATE Shop SET Size = 1 WHERE Size IS NULL;");',
                     'b.AlterColumn<string>(name: "A", type: "nvarchar(20)", maxLength: 20, oldType: "nvarchar(10)", oldMaxLength: 10);', 'b.Sql("DROP INDEX X ON Shop; DROP TABLE #t;");',
                     'b.AddForeignKey(onDelete: ReferentialAction.Cascade); b.Sql("... ON DELETE CASCADE");', '} protected override void Down( b.DropTable("Shop");'):
            self.assertEqual([], m.table_loss(code), code)

    def test_a_loss_of_the_definitions_is_seen_and_the_reason_is_asked(self):
        def file(**change):
            return {"changes": [{"kind": "model", "key": "desk.task", **change}]}
        for change in ({"remove": True}, {"at": "/payload/fields/due", "remove": True}, {"at": "/payload/fields/due/type", "change": "text"}):
            self.assertEqual(1, len(m.not_approved(FILE, json.dumps(file(**change)))), change)
            self.assertEqual([], m.not_approved(FILE, json.dumps({**file(**change), "dataLossApproved": "SCRUM-1 the rows are in the archive"})))
        for change in ({"at": "/payload/fields/due", "add": {}}, {"at": "/payload/fields/due/title/en", "change": "Due"}, {"at": "/payload/list/old", "remove": True}):
            self.assertEqual([], m.not_approved(FILE, json.dumps(file(**change))), change)
        self.assertEqual(1, len(m.not_approved(TABLE, 'b.DropTable("Shop"); // data-loss-approved: because')))
        self.assertEqual([], m.not_approved(TABLE, '// data-loss-approved: SCRUM-1 the rows are in the archive\nb.DropTable("Shop");'))


if __name__ == "__main__":
    unittest.main()
