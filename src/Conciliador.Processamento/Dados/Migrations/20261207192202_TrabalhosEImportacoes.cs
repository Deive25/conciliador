using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Conciliador.Processamento.Dados.Migrations
{
    /// <inheritdoc />
    public partial class TrabalhosEImportacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "trabalhos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    situacao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tentativas = table.Column<int>(type: "integer", nullable: false),
                    criado_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    atualizado_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    erro = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trabalhos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "importacoes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    trabalho_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nome_original = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    arquivo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    tamanho_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    recebida_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    falhou = table.Column<bool>(type: "boolean", nullable: false),
                    lidas = table.Column<int>(type: "integer", nullable: true),
                    novas = table.Column<int>(type: "integer", nullable: true),
                    atualizadas = table.Column<int>(type: "integer", nullable: true),
                    sem_mudanca = table.Column<int>(type: "integer", nullable: true),
                    total_erros = table.Column<int>(type: "integer", nullable: false),
                    erros = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_importacoes", x => x.id);
                    table.ForeignKey(
                        name: "fk_importacoes_trabalhos_trabalho_id",
                        column: x => x.trabalho_id,
                        principalTable: "trabalhos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_importacoes_tipo_sha256",
                table: "importacoes",
                columns: new[] { "tipo", "sha256" },
                unique: true,
                filter: "NOT falhou");

            migrationBuilder.CreateIndex(
                name: "ix_importacoes_trabalho_id",
                table: "importacoes",
                column: "trabalho_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "importacoes");

            migrationBuilder.DropTable(
                name: "trabalhos");
        }
    }
}
