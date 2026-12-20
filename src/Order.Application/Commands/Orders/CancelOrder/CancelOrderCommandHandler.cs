using WolverineApp.Domain.Common.Exceptions;
using Mapster;
using Microsoft.EntityFrameworkCore;
using WolverineApp.Application.Common.Interfaces;
using WolverineApp.Application.DTOs.Orders;
using WolverineApp.Domain.Orders;

namespace WolverineApp.Application.Commands.Orders.CancelOrder;

public class CancelOrderCommandHandler
{
    private readonly IUnitOfWork _unitOfWork;

    public CancelOrderCommandHandler(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<OrderDto> Handle(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await _unitOfWork.GetRepository<Order>()
            .Query(tracking: true)
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == command.OrderId, cancellationToken);

        if (order is null)
            throw new NotFoundException("Không tìm thấy đơn hàng.");

        if (!command.IsConfirmed)
        {
            throw new BusinessRuleException(
                OrderErrorCodes.ConfirmationRequired,
                $"Bạn có chắc chắn muốn hủy đơn hàng #{order.OrderNumber} (Tổng tiền: {order.TotalAmount:N0} VND) không?",
                new { order.Id, order.OrderNumber, order.TotalAmount }
            );
        }

        order.Cancel();

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return order.Adapt<OrderDto>();
    }
}
