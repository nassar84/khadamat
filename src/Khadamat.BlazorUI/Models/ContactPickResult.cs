namespace Khadamat.BlazorUI.Models;

public class ContactPickResult
{
    public bool Success { get; set; }
    public string? Name { get; set; }
    public string? Phone { get; set; }
    public bool Cancelled { get; set; }
    public bool NotSupported { get; set; }
    public bool PendingNative { get; set; }
    public string? Message { get; set; }
    public string? Error { get; set; }
}
