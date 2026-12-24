using FluentValidation;
using FluentValidation.Results;
using WolverineApp.Domain.Common.Exceptions;
using Microsoft.EntityFrameworkCore;
using WolverineApp.Application.Common.Authorization;
using WolverineApp.Application.Common.Interfaces;
using WolverineApp.Application.DTOs.Roles;
using WolverineApp.Domain.Identity;

namespace WolverineApp.Application.Commands.Roles.UpdateRole;

public record UpdateRoleCommand(
    Guid Id,
    string Name,
    string? Description,
    List<string> Permissions
) : ICommand<RoleDto>;

public class UpdateRoleCommandHandler
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITenantProvider _tenantProvider;
    private readonly IPermissionService _permissionService;

    public UpdateRoleCommandHandler(
        IUnitOfWork unitOfWork,
        ITenantProvider tenantProvider,
        IPermissionService permissionService)
    {
        _unitOfWork = unitOfWork;
        _tenantProvider = tenantProvider;
        _permissionService = permissionService;
    }

    public async Task<RoleDto> Handle(UpdateRoleCommand command, CancellationToken cancellationToken)
    {
        var tenantId = _tenantProvider.TenantId;
        var name = command.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            throw new ValidationException([new ValidationFailure("Name", "Tên vai trò là bắt buộc và tối đa 100 ký tự.")]);
        }

        var permissionCodes = command.Permissions
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (permissionCodes.Contains(PermissionCodes.Root, StringComparer.OrdinalIgnoreCase))
        {
            throw new ForbiddenException("Vai trò của đơn vị không được chứa quyền System:Root.", OrderErrorCodes.RootPermissionNotAllowed);
        }

        var knownPermissions = await _unitOfWork.GetRepository<AppPermission>().Query()
            .Where(p => permissionCodes.Contains(p.Code))
            .Select(p => p.Code)
            .ToListAsync(cancellationToken);

        if (knownPermissions.Count != permissionCodes.Count)
        {
            throw new BusinessRuleException(OrderErrorCodes.InvalidRoleOrPermission, "Có quyền chưa được đăng ký trong hệ thống.");
        }

        var role = await _unitOfWork.GetRepository<AppRole>().Query(tracking: true)
            .Include(r => r.Permissions)
            .AsTracking()
            .FirstOrDefaultAsync(r => r.Id == command.Id && r.TenantId == tenantId, cancellationToken);

        if (role is null)
        {
            throw new NotFoundException("Không tìm thấy vai trò.");
        }

        if (role.IsSystemRole)
        {
            throw new BusinessRuleException(OrderErrorCodes.SystemRoleImmutable, "Không được sửa vai trò mặc định của hệ thống.");
        }

        role.Update(name, command.Description);

        _unitOfWork.GetRepository<AppRolePermission>().DeleteRange(role.Permissions);
        role.Permissions.Clear();

        foreach (var code in permissionCodes)
        {
            var newPerm = new AppRolePermission
            {
                Id = Guid.CreateVersion7(),
                RoleId = role.Id,
                PermissionCode = code,
                TenantId = tenantId
            };
            role.Permissions.Add(newPerm);
            await _unitOfWork.GetRepository<AppRolePermission>().AddAsync(newPerm, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _permissionService.InvalidateTenantPermissionsCacheAsync(tenantId, cancellationToken);

        return new RoleDto(
            role.Id,
            role.Name,
            role.Description,
            role.TenantId,
            role.IsSystemRole,
            role.Permissions.Select(p => p.PermissionCode).ToList(),
            role.CreatedAt
        );
    }
}
