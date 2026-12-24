using WolverineApp.Domain.Common.Exceptions;
using Microsoft.EntityFrameworkCore;
using WolverineApp.Application.Common.Interfaces;
using WolverineApp.Domain.Identity;

namespace WolverineApp.Application.Commands.Roles.AssignUserRoles;

public record AssignUserRolesCommand(
    string UserId,
    List<Guid> RoleIds
) : ICommand<bool>;

public class AssignUserRolesCommandHandler
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantProvider _tenantProvider;
    private readonly IPermissionService _permissionService;
    private readonly ITenantMembershipService _tenantMembershipService;

    public AssignUserRolesCommandHandler(
        IUnitOfWork unitOfWork,
        ITenantProvider tenantProvider,
        IPermissionService permissionService,
        ITenantMembershipService tenantMembershipService)
    {
        _unitOfWork = unitOfWork;
        _tenantProvider = tenantProvider;
        _permissionService = permissionService;
        _tenantMembershipService = tenantMembershipService;
    }

    public async Task<bool> Handle(AssignUserRolesCommand command, CancellationToken cancellationToken)
    {
        var tenantId = _tenantProvider.TenantId;
        var normalizedUserId = command.UserId.Trim();

        var roleRepository = _unitOfWork.GetRepository<AppRole>();
        var userRoleRepository = _unitOfWork.GetRepository<AppUserRole>();
        var isTenantMember = await _tenantMembershipService.IsActiveMemberAsync(
            normalizedUserId, tenantId, cancellationToken);

        if (!isTenantMember)
        {
            throw new BusinessRuleException(OrderErrorCodes.UserNotTenantMember, "Người dùng không phải thành viên đang hoạt động của đơn vị.");
        }

        var validRoles = await roleRepository.Query()
            .Where(r => command.RoleIds.Contains(r.Id)
                        && r.TenantId == tenantId
                        && !r.IsDeleted
                        && !r.IsSystemRole)
            .ToListAsync(cancellationToken);

        if (validRoles.Count != command.RoleIds.Distinct().Count())
        {
            throw new BusinessRuleException(OrderErrorCodes.InvalidRoleOrPermission, "Có vai trò không hợp lệ với đơn vị hiện tại.");
        }

        var oldUserRoles = await userRoleRepository.Query(tracking: true)
            .Where(ur => ur.UserId == normalizedUserId && ur.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        userRoleRepository.DeleteRange(oldUserRoles);

        foreach (var roleId in command.RoleIds)
        {
            await userRoleRepository.AddAsync(new AppUserRole
            {
                Id = Guid.CreateVersion7(),
                UserId = normalizedUserId,
                RoleId = roleId,
                TenantId = tenantId
            }, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _permissionService.InvalidateUserPermissionsCacheAsync(normalizedUserId, tenantId, cancellationToken);

        return true;
    }
}
