using System;
using System.Collections.Generic;

namespace Khadamat.Application.DTOs;

public class UserLookupDto
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? ProfileImageUrl { get; set; }
    public string? Gender { get; set; }
    public string Role { get; set; } = "User";
    public bool IsProvider { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsVerified { get; set; }
    public int? CityId { get; set; }
    public string? CityName { get; set; }
    public string? GovernorateName { get; set; }
    public int? ProviderProfileId { get; set; }
    public string? BusinessName { get; set; }
    public int ServicesCount { get; set; }
    public DateTime CreatedAt { get; set; }

    public string LocationDisplay => !string.IsNullOrWhiteSpace(CityName)
        ? (!string.IsNullOrWhiteSpace(GovernorateName) ? $"{CityName}، {GovernorateName}" : CityName)
        : "بدون موقع";
}

public class UserLookupPagedResult
{
    public List<UserLookupDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public bool HasMore { get; set; }
}
