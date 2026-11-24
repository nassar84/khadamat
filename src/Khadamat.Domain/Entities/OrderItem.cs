using System.ComponentModel.DataAnnotations;

namespace Khadamat.Domain.Entities;

public class OrderItem : BaseEntity
{
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public int MenuItemId { get; set; }

    [Required]
    [MaxLength(200)]
    public string ItemName { get; set; } = string.Empty;

    public decimal UnitPrice { get; set; }

    public int Quantity { get; set; } = 1;

    public decimal SubTotal { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}
