using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conciliador.Processamento.Dados.Migrations
{
    /// <inheritdoc />
    public partial class VendasEParcelas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "parcelas",
                columns: table => new
                {
                    nsu = table.Column<long>(type: "bigint", nullable: false),
                    parcela = table.Column<int>(type: "integer", nullable: false),
                    autorizacao = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    data_hora_venda = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    bandeira = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    modalidade = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    total_parcelas = table.Column<int>(type: "integer", nullable: false),
                    final_cartao = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    valor_bruto = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    taxa = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    valor_liquido = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    data_pagamento = table.Column<DateOnly>(type: "date", nullable: false),
                    situacao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    importacao_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parcelas", x => new { x.nsu, x.parcela });
                    table.ForeignKey(
                        name: "fk_parcelas_importacoes_importacao_id",
                        column: x => x.importacao_id,
                        principalTable: "importacoes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vendas",
                columns: table => new
                {
                    id_venda = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    data_hora = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    valor = table.Column<decimal>(type: "numeric(14,2)", nullable: false),
                    forma = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    bandeira = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    parcelas = table.Column<int>(type: "integer", nullable: false),
                    nsu = table.Column<long>(type: "bigint", nullable: true),
                    situacao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    importacao_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendas", x => x.id_venda);
                    table.ForeignKey(
                        name: "fk_vendas_importacoes_importacao_id",
                        column: x => x.importacao_id,
                        principalTable: "importacoes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_parcelas_importacao_id",
                table: "parcelas",
                column: "importacao_id");

            migrationBuilder.CreateIndex(
                name: "ix_vendas_importacao_id",
                table: "vendas",
                column: "importacao_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "parcelas");

            migrationBuilder.DropTable(
                name: "vendas");
        }
    }
}
