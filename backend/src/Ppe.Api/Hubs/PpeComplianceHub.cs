using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Ppe.Api.Security;

namespace Ppe.Api.Hubs;

[Authorize(Policy = Policies.View)]
public sealed class PpeComplianceHub : Hub;
