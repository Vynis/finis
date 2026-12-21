using Finis.Api.DTOs;

namespace Finis.Api.Services;

public interface INubankImportService
{
    Task<NubankCsvPreviewResponseDto> GeneratePreviewAsync(int userId, int creditCardId, string csvContent, int? accountId = null);
    Task<NubankConsolidateResponseDto> ConsolidateAsync(int userId, NubankConsolidateRequestDto dto);
}
