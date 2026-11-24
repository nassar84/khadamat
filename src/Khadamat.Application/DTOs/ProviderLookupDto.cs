namespace Khadamat.Application.DTOs;

public class ProviderLookupDto
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string? ContactNumber { get; set; }
    public string? CityName { get; set; }
    public bool Verified { get; set; }

    public string DisplayName => !string.IsNullOrWhiteSpace(CityName) 
        ? $"{BusinessName} ({CityName})" 
        : BusinessName;
}
