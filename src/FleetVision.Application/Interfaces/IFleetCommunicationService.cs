using System.Security.Claims;
using FleetVision.Core.DTOs;

namespace FleetVision.Application.Interfaces;

public interface IFleetCommunicationService
{
    Task<(bool Authorized, SosAlertPayloadDto? Payload, string? Error)> TriggerSosAsync(
        ClaimsPrincipal actor,
        TriggerSosDto dto,
        CancellationToken ct = default);

    Task<(bool Authorized, List<FleetMessageDto> Messages, string? Error)> SendMessageAsync(
        ClaimsPrincipal actor,
        SendFleetMessageDto dto,
        CancellationToken ct = default);
}
