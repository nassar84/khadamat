namespace Khadamat.Domain.Enums;

/// <summary>
/// يحدد طبيعة التفاعل مع الخدمة (منيو وطلبات أم حجز مواعيد أم للعرض فقط)
/// </summary>
public enum ServiceInteractionMode
{
    MenuOrder = 0,
    AppointmentBooking = 1,
    Both = 2,
    InfoOnly = 3
}
