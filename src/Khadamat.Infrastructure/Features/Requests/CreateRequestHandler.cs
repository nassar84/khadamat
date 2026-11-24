using MediatR;
using Khadamat.Application.Common.Models;
using Khadamat.Application.Features.Requests.Commands;
using Khadamat.Application.Interfaces;
using Khadamat.Infrastructure.Persistence;
using Khadamat.Domain.Entities;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using System;

namespace Khadamat.Infrastructure.Features.Requests;

public class CreateRequestHandler : IRequestHandler<CreateRequestCommand, ApiResponse<int>>
{
    private readonly KhadamatDbContext _context;
    private readonly INotificationService _notificationService;

    public CreateRequestHandler(KhadamatDbContext context, INotificationService notificationService)
    {
        _context = context;
        _notificationService = notificationService;
    }

    public async Task<ApiResponse<int>> Handle(CreateRequestCommand request, CancellationToken cancellationToken)
    {
        try
        {
            var service = await _context.Services
                .Include(s => s.Category).ThenInclude(c => c!.MainCategory)
                .Include(s => s.SubCategory).ThenInclude(sc => sc!.Category).ThenInclude(c => c!.MainCategory)
                .FirstOrDefaultAsync(s => s.Id == request.ServiceId, cancellationToken);
            if (service == null) return ApiResponse<int>.Fail("الخدمة المطلوبة غير موجودة");

            // Government services are view-only: no service requests
            bool isGovernment = 
                (service.Category?.MainCategory != null && (service.Category.MainCategory.Name.Contains("حكوم") || service.Category.MainCategory.Color == "gov" || service.Category.MainCategoryId == 10)) ||
                (service.SubCategory?.Category?.MainCategory != null && (service.SubCategory.Category.MainCategory.Name.Contains("حكوم") || service.SubCategory.Category.MainCategory.Color == "gov" || service.SubCategory.Category.MainCategoryId == 10)) ||
                (service.Category != null && service.Category.Name.Contains("حكوم")) ||
                (service.SubCategory != null && service.SubCategory.Name.Contains("حكوم"));

            if (isGovernment)
                return ApiResponse<int>.Fail("الخدمات الحكومية للعرض والاستعلام فقط ولا تقبل إرسال الطلبات");

            int providerId = service.ProviderProfileId;

            // Ensure ProviderId points to a valid existing ProviderProfile
            if (providerId <= 0 || !await _context.ProviderProfiles.AnyAsync(p => p.Id == providerId, cancellationToken))
            {
                var existingProvider = await _context.ProviderProfiles.FirstOrDefaultAsync(cancellationToken);
                if (existingProvider != null)
                {
                    providerId = existingProvider.Id;
                }
                else
                {
                    // Create a provider profile if none exists
                    var newProfile = new ProviderProfile
                    {
                        BusinessName = "مزود خدمة",
                        UserId = request.UserId,
                        Verified = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.ProviderProfiles.Add(newProfile);
                    await _context.SaveChangesAsync(cancellationToken);
                    providerId = newProfile.Id;
                }
            }

            var serviceRequest = new ServiceRequest
            {
                ServiceId = request.ServiceId,
                ProviderId = providerId,
                UserId = request.UserId,
                Notes = request.Notes,
                PreferredDate = request.PreferredDate,
                Status = Domain.Enums.RequestStatus.Pending,
                CreatedAt = DateTime.UtcNow
            };

            _context.ServiceRequests.Add(serviceRequest);
            await _context.SaveChangesAsync(cancellationToken);

            // Notify Provider of new request (DB + Real-time SignalR)
            try
            {
                var providerProfile = await _context.ProviderProfiles.FindAsync(new object[] { providerId }, cancellationToken);
                if (providerProfile != null && !string.IsNullOrEmpty(providerProfile.UserId))
                {
                    await _notificationService.SendNotificationAsync(
                        providerProfile.UserId,
                        "طلب خدمة جديد 🔔",
                        $"لديك طلب جديد لخدمة: {service.Name}",
                        "Order",
                        "/provider/incoming-requests"
                    );
                }

                // If service was created by Admin or belongs to Management, notify creator / admin users
                if (!string.IsNullOrEmpty(service.UserCreated) && service.UserCreated != providerProfile?.UserId)
                {
                    await _notificationService.SendNotificationAsync(
                        service.UserCreated,
                        "طلب خدمة جديد وارد للإدارة 🔔",
                        $"تم استلام طلب جديد من عميل لخدمة الإدارة: {service.Name}",
                        "Order",
                        "/admin/requests"
                    );
                }
                else if (providerProfile?.BusinessName?.Contains("إدارة") == true || providerProfile?.BusinessName?.Contains("ادارة") == true)
                {
                    var adminUserIds = await (from u in _context.Users
                                              join ur in _context.UserRoles on u.Id equals ur.UserId
                                              join r in _context.Roles on ur.RoleId equals r.Id
                                              where r.Name == "SuperAdmin" || r.Name == "Admin" || r.Name == "SystemAdmin"
                                              select u.Id).Distinct().ToListAsync(cancellationToken);
                    foreach (var adminId in adminUserIds)
                    {
                        if (adminId != providerProfile?.UserId)
                        {
                            await _notificationService.SendNotificationAsync(
                                adminId,
                                "طلب خدمة جديد وارد للإدارة 🔔",
                                $"تم استلام طلب جديد من عميل لخدمة: {service.Name}",
                                "Order",
                                "/admin/requests"
                            );
                        }
                    }
                }
            }
            catch (Exception notifEx)
            {
                Console.WriteLine($"Failed to send notification: {notifEx.Message}");
            }

            return ApiResponse<int>.Succeed(serviceRequest.Id);
        }
        catch (Exception ex)
        {
            return ApiResponse<int>.Fail($"فشل في إرسال الطلب: {ex.Message}");
        }
    }
}
