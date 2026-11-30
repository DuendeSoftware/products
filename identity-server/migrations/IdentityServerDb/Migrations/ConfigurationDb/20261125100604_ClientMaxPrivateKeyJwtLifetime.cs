// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IdentityServerDb.Migrations.ConfigurationDb;

/// <inheritdoc />
public partial class ClientMaxPrivateKeyJwtLifetime : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<int>(
            name: "MaxPrivateKeyJwtLifetime",
            table: "Clients",
            type: "int",
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "MaxPrivateKeyJwtLifetime",
            table: "Clients");
}
