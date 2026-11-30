// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IdentityServerDb.Migrations.ConfigurationDb;

/// <inheritdoc />
public partial class AddSamlSingleLogoutServices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SingleLogoutServiceBinding",
            table: "SamlServiceProviders");

        migrationBuilder.DropColumn(
            name: "SingleLogoutServiceLocation",
            table: "SamlServiceProviders");

        migrationBuilder.CreateTable(
            name: "SamlSingleLogoutServices",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Location = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                Binding = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                SamlServiceProviderId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SamlSingleLogoutServices", x => x.Id);
                table.ForeignKey(
                    name: "FK_SamlSingleLogoutServices_SamlServiceProviders_SamlServiceProviderId",
                    column: x => x.SamlServiceProviderId,
                    principalTable: "SamlServiceProviders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SamlSingleLogoutServices_SamlServiceProviderId_Binding",
            table: "SamlSingleLogoutServices",
            columns: new[] { "SamlServiceProviderId", "Binding" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SamlSingleLogoutServices");

        migrationBuilder.AddColumn<int>(
            name: "SingleLogoutServiceBinding",
            table: "SamlServiceProviders",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SingleLogoutServiceLocation",
            table: "SamlServiceProviders",
            type: "nvarchar(400)",
            maxLength: 400,
            nullable: true);
    }
}
