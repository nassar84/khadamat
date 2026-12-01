using System.Net.Http.Json;
using System.Net.Http.Headers;
using Khadamat.BlazorUI.Models;

namespace Khadamat.BlazorUI.Services;

public class MenuApi
{
    private readonly HttpClient _http;

    public MenuApi(HttpClient http)
    {
        _http = http;
    }

    private string Base(int serviceId) => $"v1/services/{serviceId}/menu";

    // ── Menu ──────────────────────────────────────────────────────────────
    public async Task<ServiceMenuViewModel?> GetMenuAsync(int serviceId)
    {
        try
        {
            return await _http.GetFromJsonAsync<ServiceMenuViewModel>(Base(serviceId));
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> CreateMenuAsync(int serviceId, SaveMenuRequest req)
    {
        var resp = await _http.PostAsJsonAsync(Base(serviceId), req);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateMenuAsync(int serviceId, SaveMenuRequest req)
    {
        var resp = await _http.PutAsJsonAsync(Base(serviceId), new { req.Description, req.IsActive });
        return resp.IsSuccessStatusCode;
    }

    // ── Categories ────────────────────────────────────────────────────────
    public async Task<int?> AddCategoryAsync(int serviceId, SaveCategoryRequest req)
    {
        var resp = await _http.PostAsJsonAsync($"{Base(serviceId)}/categories", req);
        if (!resp.IsSuccessStatusCode) return null;
        var result = await resp.Content.ReadFromJsonAsync<IdResult>();
        return result?.Id;
    }

    public async Task<bool> UpdateCategoryAsync(int serviceId, int categoryId, SaveCategoryRequest req)
    {
        var resp = await _http.PutAsJsonAsync($"{Base(serviceId)}/categories/{categoryId}", req);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteCategoryAsync(int serviceId, int categoryId)
    {
        var resp = await _http.DeleteAsync($"{Base(serviceId)}/categories/{categoryId}");
        return resp.IsSuccessStatusCode;
    }

    // ── Items ─────────────────────────────────────────────────────────────
    public async Task<int?> AddItemAsync(int serviceId, int categoryId, SaveMenuItemRequest req)
    {
        var resp = await _http.PostAsJsonAsync($"{Base(serviceId)}/categories/{categoryId}/items", req);
        if (!resp.IsSuccessStatusCode) return null;
        var result = await resp.Content.ReadFromJsonAsync<IdResult>();
        return result?.Id;
    }

    public async Task<bool> UpdateItemAsync(int serviceId, int categoryId, int itemId, SaveMenuItemRequest req)
    {
        var resp = await _http.PutAsJsonAsync($"{Base(serviceId)}/categories/{categoryId}/items/{itemId}", req);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteItemAsync(int serviceId, int categoryId, int itemId)
    {
        var resp = await _http.DeleteAsync($"{Base(serviceId)}/categories/{categoryId}/items/{itemId}");
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> SetAvailabilityAsync(int serviceId, int categoryId, int itemId, bool isAvailable)
    {
        var resp = await _http.PatchAsJsonAsync(
            $"{Base(serviceId)}/categories/{categoryId}/items/{itemId}/availability",
            new { IsAvailable = isAvailable });
        return resp.IsSuccessStatusCode;
    }

    // ── Offers ────────────────────────────────────────────────────────────
    public async Task<bool> SetOfferAsync(int serviceId, int categoryId, int itemId, SaveOfferRequest req)
    {
        var resp = await _http.PostAsJsonAsync(
            $"{Base(serviceId)}/categories/{categoryId}/items/{itemId}/offer", req);
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteOfferAsync(int serviceId, int categoryId, int itemId)
    {
        var resp = await _http.DeleteAsync(
            $"{Base(serviceId)}/categories/{categoryId}/items/{itemId}/offer");
        return resp.IsSuccessStatusCode;
    }

    // ── Image Upload ──────────────────────────────────────────────────────
    public async Task<string?> UploadItemImageAsync(int serviceId, int categoryId, int itemId, Stream imageStream, string fileName)
    {
        using var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(imageStream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/webp");
        content.Add(fileContent, "file", fileName);

        var resp = await _http.PostAsync(
            $"{Base(serviceId)}/categories/{categoryId}/items/{itemId}/image", content);

        if (!resp.IsSuccessStatusCode) return null;
        var result = await resp.Content.ReadFromJsonAsync<ImageUploadResult>();
        return result?.ImageUrl;
    }

    public async Task<bool> DeleteItemImageAsync(int serviceId, int categoryId, int itemId)
    {
        var resp = await _http.DeleteAsync(
            $"{Base(serviceId)}/categories/{categoryId}/items/{itemId}/image");
        return resp.IsSuccessStatusCode;
    }

    // ── Menu Page Images & Cropping ───────────────────────────────────────
    public async Task<List<string>> GetMenuPageImagesAsync(int serviceId)
    {
        try
        {
            var res = await _http.GetFromJsonAsync<List<string>>($"{Base(serviceId)}/page-images");
            return res ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    public async Task<CropResult?> CropMenuItemImageAsync(int serviceId, CropMenuItemImageRequest req)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync($"{Base(serviceId)}/crop-item-image", req);
            if (resp.IsSuccessStatusCode)
            {
                return await resp.Content.ReadFromJsonAsync<CropResult>();
            }
            var err = await resp.Content.ReadFromJsonAsync<CropResult>();
            return err ?? new CropResult { Success = false, Message = $"Error: {resp.StatusCode}" };
        }
        catch (Exception ex)
        {
            return new CropResult { Success = false, Message = ex.Message };
        }
    }

    private record IdResult(int Id);
    private record ImageUploadResult(string ImageUrl);
}
