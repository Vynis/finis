using System.Text;
using Finis.Api.DTOs;
using Finis.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finis.Api.Controllers;

[Authorize]
[Route("api/[controller]")]
public class ImportController : BaseApiController
{
    private readonly INubankImportService _nubankImportService;

    public ImportController(INubankImportService nubankImportService)
    {
        _nubankImportService = nubankImportService;
    }

    /// <summary>
    /// Gera a prévia dos lançamentos do CSV Nubank comparando com lançamentos existentes.
    /// Aceita multipart/form-data com o arquivo CSV ou texto colado.
    /// </summary>
    [HttpPost("nubank/preview")]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<NubankCsvPreviewResponseDto>> PreviewNubank([FromForm] NubankCsvPreviewFormDto form)
    {
        var userId = GetUserId();

        if (form.CreditCardId <= 0)
        {
            return BadRequest(new { message = "O ID do cartão de crédito é obrigatório." });
        }

        string csvContent = string.Empty;

        if (form.File != null && form.File.Length > 0)
        {
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                await form.File.CopyToAsync(ms);
                bytes = ms.ToArray();
            }

            try
            {
                // Try UTF-8 first (strict)
                var utf8 = new UTF8Encoding(false, true);
                csvContent = utf8.GetString(bytes);
            }
            catch
            {
                // Fallback to ISO-8859-1 (Latin1) in case of non-UTF8 Windows encoding
                csvContent = Encoding.GetEncoding("ISO-8859-1").GetString(bytes);
            }
        }
        else if (!string.IsNullOrWhiteSpace(form.CsvContent))
        {
            csvContent = form.CsvContent;
        }
        else
        {
            return BadRequest(new { message = "Nenhum arquivo ou conteúdo CSV fornecido." });
        }

        if (string.IsNullOrWhiteSpace(csvContent))
        {
            return BadRequest(new { message = "O conteúdo do arquivo CSV está vazio." });
        }

        try
        {
            var preview = await _nubankImportService.GeneratePreviewAsync(userId, form.CreditCardId, csvContent, form.AccountId);
            return Ok(preview);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = "Erro ao processar arquivo CSV do Nubank: " + ex.Message });
        }
    }

    /// <summary>
    /// Versão JSON da geração de prévia.
    /// </summary>
    [HttpPost("nubank/preview-json")]
    [Consumes("application/json")]
    public async Task<ActionResult<NubankCsvPreviewResponseDto>> PreviewNubankJson([FromBody] NubankCsvPreviewRequestDto dto)
    {
        var userId = GetUserId();

        if (dto.CreditCardId <= 0)
        {
            return BadRequest(new { message = "O ID do cartão de crédito é obrigatório." });
        }

        if (string.IsNullOrWhiteSpace(dto.CsvContent))
        {
            return BadRequest(new { message = "O conteúdo do arquivo CSV está vazio." });
        }

        try
        {
            var preview = await _nubankImportService.GeneratePreviewAsync(userId, dto.CreditCardId, dto.CsvContent, dto.AccountId);
            return Ok(preview);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = "Erro ao processar arquivo CSV do Nubank: " + ex.Message });
        }
    }

    /// <summary>
    /// Executa a consolidação segura dos lançamentos aprovados na conferência da prévia.
    /// </summary>
    [HttpPost("nubank/consolidate")]
    public async Task<ActionResult<NubankConsolidateResponseDto>> ConsolidateNubank([FromBody] NubankConsolidateRequestDto dto)
    {
        var userId = GetUserId();

        if (dto.CreditCardId <= 0)
        {
            return BadRequest(new { message = "Cartão de crédito inválido." });
        }

        if (dto.Rows == null || dto.Rows.Count == 0)
        {
            return BadRequest(new { message = "Nenhum lançamento foi selecionado para consolidação." });
        }

        try
        {
            var result = await _nubankImportService.ConsolidateAsync(userId, dto);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = "Erro durante a consolidação: " + ex.Message });
        }
    }
}
