using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using User.Api.Error.Exceptions;
using User.Api.Operation.Response;
using User.Api.Persistence;

namespace User.Api.Operation.Query
{
    public class UserSearchQueryHandler : IRequestHandler<UserSearchQuery, UserResponse>
    {
        private readonly UserDbContext _context;

        public UserSearchQueryHandler(UserDbContext context)
        {
            _context = context;
        }

        public async Task<UserResponse> Handle(UserSearchQuery request, CancellationToken cancellationToken)
        {
            var dao = await _context.Users.FirstOrDefaultAsync(
                x => x.Email.Equals(request.Email) && (request.MinAge == null || x.Age >= request.MinAge),
                cancellationToken);
            if (dao == null)
                throw new NotFoundException($"User doesn't exist with {Criteria(request)}");

            return new UserResponse
            {
                Id = dao.Id,
                Name = dao.Name,
                Email = dao.Email,
                Age = dao.Age,
            };
        }

        private static string Criteria(UserSearchQuery request) =>
            request.MinAge == null
                ? $"email : {request.Email}"
                : $"email : {request.Email} and minimum age : {request.MinAge}";
    }
}
