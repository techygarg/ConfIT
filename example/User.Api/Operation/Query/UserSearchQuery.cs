using MediatR;
using User.Api.Operation.Response;

namespace User.Api.Operation.Query
{
    public class UserSearchQuery : IRequest<UserResponse>
    {
        public string Email { get; set; }
        public int? MinAge { get; set; }
    }
}
