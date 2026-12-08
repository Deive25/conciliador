using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Conciliador.Processamento.Dados.Migrations
{
    /// <inheritdoc />
    public partial class ContratoEConciliacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conciliacoes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    trabalho_id = table.Column<long>(type: "bigint", nullable: false),
                    de = table.Column<DateOnly>(type: "date", nullable: false),
                    ate = table.Column<DateOnly>(type: "date", nullable: false),
                    criada_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resumo = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conciliacoes", x => x.id);
                    table.ForeignKey(
                        name: "fk_conciliacoes_trabalhos_trabalho_id",
                        column: x => x.trabalho_id,
                        principalTable: "trabalhos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "condicoes_contrato",
                columns: table => new
                {
                    bandeira = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    faixa = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    taxa = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    prazo_dias = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_condicoes_contrato", x => new { x.bandeira, x.faixa });
                });

            migrationBuilder.CreateTable(
                name: "divergencias",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conciliacao_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    data = table.Column<DateOnly>(type: "date", nullable: false),
                    id_venda = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    nsus = table.Column<long[]>(type: "bigint[]", nullable: false),
                    valor = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    detalhe = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_divergencias", x => x.id);
                    table.ForeignKey(
                        name: "fk_divergencias_conciliacoes_conciliacao_id",
                        column: x => x.conciliacao_id,
                        principalTable: "conciliacoes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conciliacoes_trabalho_id",
                table: "conciliacoes",
                column: "trabalho_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_divergencias_conciliacao_id_tipo",
                table: "divergencias",
                columns: new[] { "conciliacao_id", "tipo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "condicoes_contrato");

            migrationBuilder.DropTable(
                name: "divergencias");

            migrationBuilder.DropTable(
                name: "conciliacoes");
        }
    }
}
