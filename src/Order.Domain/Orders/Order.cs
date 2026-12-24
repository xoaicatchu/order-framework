using WolverineApp.Domain.Common.Exceptions;
using WolverineApp.Domain.Common;
using WolverineApp.Domain.Events;

namespace WolverineApp.Domain.Orders;

public class Order : BaseAuditableEntity
{
    public string OrderNumber { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public List<OrderItem> Items { get; set; } = [];

    public static Order Create(string customerName, string customerEmail, string tenantId, IEnumerable<OrderItem> items)
    {
        var order = new Order
        {
            Id = Guid.CreateVersion7(),
            OrderNumber = $"ORD-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString()[..8].ToUpperInvariant()}",
            CustomerName = customerName,
            CustomerEmail = customerEmail,
            TenantId = tenantId,
            Status = OrderStatus.Pending
        };

        foreach (var item in items)
        {
            item.OrderId = order.Id;
            if (item.Id == Guid.Empty) item.Id = Guid.CreateVersion7();
            if (item.Total == 0) item.Total = item.Quantity * item.UnitPrice;
            order.Items.Add(item);
        }

        order.TotalAmount = order.Items.Sum(i => i.Total);

        // Tự động phát sinh Domain Event khi tạo đơn hàng
        order.AddDomainEvent(new OrderCreatedDomainEvent(
            order.Id,
            order.OrderNumber,
            order.CustomerName,
            order.CustomerEmail,
            order.TotalAmount,
            order.TenantId));

        return order;
    }

    public void Confirm()
    {
        TransitionTo(OrderStatus.Confirmed, OrderStatus.Pending);
    }

    public void StartProcessing()
    {
        TransitionTo(OrderStatus.Processing, OrderStatus.Confirmed);
    }

    public void Ship()
    {
        TransitionTo(OrderStatus.Shipped, OrderStatus.Processing);
    }

    public void Deliver()
    {
        TransitionTo(OrderStatus.Delivered, OrderStatus.Shipped);
    }

    private void TransitionTo(OrderStatus newStatus, OrderStatus requiredCurrentStatus)
    {
        if (Status != requiredCurrentStatus)
        {
            throw new BusinessRuleException(OrderErrorCodes.InvalidStatusTransition, $"Không thể chuyển đơn hàng từ '{Status}' sang '{newStatus}'.");
        }

        var oldStatus = Status;
        Status = newStatus;

        // Tự động phát sinh Domain Event khi thay đổi trạng thái
        AddDomainEvent(new OrderStatusChangedDomainEvent(
            Id,
            OrderNumber,
            oldStatus,
            newStatus,
            TenantId));
    }

    public void Cancel()
    {
        if (Status == OrderStatus.Cancelled)
            throw new BusinessRuleException(OrderErrorCodes.OrderAlreadyCancelled, "Đơn hàng đã bị hủy trước đó.");

        if (Status == OrderStatus.Shipped || Status == OrderStatus.Delivered)
            throw new BusinessRuleException(OrderErrorCodes.OrderCannotBeCancelled, $"Không thể hủy đơn hàng ở trạng thái '{Status}'.");

        Status = OrderStatus.Cancelled;

        // Tự động phát sinh Domain Event khi hủy đơn
        AddDomainEvent(new OrderCancelledDomainEvent(
            Id,
            OrderNumber,
            TotalAmount,
            CustomerEmail,
            TenantId));
    }
}
