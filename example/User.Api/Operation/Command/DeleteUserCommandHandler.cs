using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using User.Api.Error.Exceptions;
using User.Api.Persistence;

namespace User.Api.Operation.Command
{
    public class DeleteUserCommandHandler : IRequestHandler<DeleteUserCommand>
    {
        private readonly UserDbContext _context;

        public DeleteUserCommandHandler(UserDbContext context)
        {
            _context = context;
        }

        public async Task Handle(DeleteUserCommand command, CancellationToken cancellationToken)
        {
            var user = await _context.Users.FirstOrDefaultAsync(x => x.Id.Equals(command.Id), cancellationToken);
            if (user == null)
                throw new NotFoundException($"User doesn't exist with Id : {command.Id}");

            _context.Users.Remove(user);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
