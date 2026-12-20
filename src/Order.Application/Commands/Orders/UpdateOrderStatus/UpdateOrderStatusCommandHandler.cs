using WolverineApp.Domain.Common.Exceptions;
using Mapster;
using Microsoft.EntityFrameworkCore;
using WolverineApp.Application.Common.Interfaces;
using WolverineApp.Application.DTOs.Orders;
using WolverineApp.Domain.Orders;

namespace WolverineApp.Application.Commands.Orders.UpdateOrderStatus;

public class UpdateOrderStatusCommandHandler
{
    private readonly IUnitOfWork _unitOfWork;

    public UpdateOrderStatusCommandHandler(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<OrderDto> Handle(UpdateOrderStatusCommand command, CancellationToken cancellationToken)
    {
        var order = await _unitOfWork.GetRepository<Order>()
            .Query(tracking: true)
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == command.OrderId, cancellationToken);

        if (order is null)
            throw new NotFoundException("Không tìm thấy đơn hàng.");

        var newStatus = Enum.Parse<OrderStatus>(command.Status, true);
        switch (newStatus)
        {
            case OrderStatus.Confirmed:
                order.Confirm();
                break;
            case OrderStatus.Processing:
                order.StartProcessing();
                break;
            case OrderStatus.Shipped:
                order.Ship();
                break;
            case OrderStatus.Delivered:
                order.Deliver();
                break;
            case OrderStatus.Pending:
                throw new BusinessRuleException(OrderErrorCodes.CannotReturnToPending, "Không thể đưa đơn hàng về trạng thái Pending.");
            case OrderStatus.Cancelled:
                throw new BusinessRuleException(OrderErrorCodes.UseCancelEndpoint, "Hãy dùng chức năng hủy đơn (quyền Orders:Cancel) để hủy đơn hàng.");
            default:
                throw new BusinessRuleException(OrderErrorCodes.InvalidStatusTransition, "Trạng thái đơn hàng không được hỗ trợ.");
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return order.Adapt<OrderDto>();
    }
}
