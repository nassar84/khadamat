using System.Net.Http.Json;
using Khadamat.BlazorUI.Models;

namespace Khadamat.BlazorUI.Services;

public class OrderApi
{
    private readonly HttpClient _http;

    public OrderApi(HttpClient http)
    {
        _http = http;
    }

    public async Task<CreateOrderResponse?> CreateOrderAsync(CreateOrderRequest req)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync("v1/orders", req);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<CreateOrderResponse>();
        }
        catch
        {
            return null;
        }
    }

    public async Task<List<OrderViewModel>> GetMyOrdersAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<List<OrderViewModel>>("v1/orders/my-orders") ?? new();
        }
        catch
        {
            return new();
        }
    }

    public async Task<List<OrderViewModel>> GetServiceOrdersAsync(int serviceId)
    {
        try
        {
            return await _http.GetFromJsonAsync<List<OrderViewModel>>($"v1/orders/service/{serviceId}") ?? new();
        }
        catch
        {
            return new();
        }
    }

    public async Task<bool> UpdateOrderStatusAsync(int orderId, int status)
    {
        try
        {
            var resp = await _http.PutAsJsonAsync($"v1/orders/{orderId}/status", new { status });
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}
