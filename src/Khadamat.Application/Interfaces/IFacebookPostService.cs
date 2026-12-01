using System.Threading;
using System.Threading.Tasks;

namespace Khadamat.Application.Interfaces;

public class FacebookPostResult
{
    public bool Success { get; set; }
    public string? PostId { get; set; }
    public string? PhotoId { get; set; }
    public string? Message { get; set; }
    public string? ErrorMessage { get; set; }

    public static FacebookPostResult Succeeded(string postId, string? photoId = null, string? message = null) =>
        new() { Success = true, PostId = postId, PhotoId = photoId, Message = message };

    public static FacebookPostResult Failed(string errorMessage) =>
        new() { Success = false, ErrorMessage = errorMessage };
}

public interface IFacebookPostService
{
    /// <summary>
    /// Posts a welcome / promotional announcement for a newly created or approved service to the Khadamawy Facebook Page,
    /// with an image of the service card attached.
    /// </summary>
    Task<FacebookPostResult> PostServiceWelcomeAsync(int serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a test post to the configured Facebook Page to verify Page ID and Page Access Token permissions.
    /// </summary>
    Task<FacebookPostResult> TestPostAsync(string message, CancellationToken cancellationToken = default);
}
