using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameVerse.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddQuestionHint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Hint",
                table: "Questions",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Hint",
                table: "Questions");
        }
    }
}
