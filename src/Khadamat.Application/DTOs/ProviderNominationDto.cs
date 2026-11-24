using System;

namespace Khadamat.Application.DTOs;

public class CreateNominationRequest
{
    public string ProviderName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Profession { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? Notes { get; set; }
    public string? NominatedByName { get; set; }
    public string? NominatedByPhone { get; set; }

    // Hierarchy metadata (optional)
    public int? MainCategoryId { get; set; }
    public string? MainCategoryName { get; set; }
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public int? SubCategoryId { get; set; }
    public string? SubCategoryName { get; set; }
    public string? ServiceName { get; set; }

    public int? GovernorateId { get; set; }
    public string? GovernorateName { get; set; }
    public int? CityId { get; set; }
    public string? CityName { get; set; }
    public string? AreaDetail { get; set; }
}

public class ProviderNominationDto
{
    public int Id { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Profession { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? Notes { get; set; }
    public string? NominatedByUserId { get; set; }
    public string? NominatedByName { get; set; }
    public string? NominatedByPhone { get; set; }
    public string Status { get; set; } = "جديد";
    public string? AdminNotes { get; set; }
    public DateTime? ContactedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UpdateNominationStatusRequest
{
    public string Status { get; set; } = string.Empty;
    public string? AdminNotes { get; set; }
}

public class UpdateProviderNominationRequest
{
    public string ProviderName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Profession { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? Notes { get; set; }
    public string? NominatedByName { get; set; }
    public string? NominatedByPhone { get; set; }
    public string? Status { get; set; }
    public string? AdminNotes { get; set; }
}

public class UpdateNominationStatusResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class NominationSubmitResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int NominationId { get; set; }
    public string WhatsAppUrl { get; set; } = string.Empty;
    public string WhatsAppMessage { get; set; } = string.Empty;
}

public class NominationStatsDto
{
    public int Total { get; set; }
    public int NewCount { get; set; }
    public int ContactedCount { get; set; }
    public int JoinedCount { get; set; }
}

public class NominationsAdminResponse
{
    public bool Success { get; set; }
    public int Total { get; set; }
    public System.Collections.Generic.List<ProviderNominationDto> Items { get; set; } = new();
    public NominationStatsDto? Stats { get; set; }
}
