using MediatR;

namespace User.Api.Operation.Command
{
    public class DeleteUserCommand : IRequest
    {
        public int Id { get; set; }
    }
}
