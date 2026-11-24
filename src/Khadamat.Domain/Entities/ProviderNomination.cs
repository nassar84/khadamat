using System;

namespace Khadamat.Domain.Entities;

public class ProviderNomination : BaseEntity
{
    public string ProviderName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Profession { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? Notes { get; set; }

    // User who made the nomination
    public string? NominatedByUserId { get; set; }
    public string? NominatedByName { get; set; }
    public string? NominatedByPhone { get; set; }

    /// <summary>
    /// جديد (New), تم التواصل (Contacted), تم الانضمام (Joined), غير مهتم (Rejected)
    /// </summary>
    public string Status { get; set; } = "جديد";
    public string? AdminNotes { get; set; }
    public DateTime? ContactedAt { get; set; }
}
