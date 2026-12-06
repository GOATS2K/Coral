using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services
{
    public interface IPaginationService
    {
        /// <summary>A page of <typeparamref name="TSourceType"/>, newest id first, projected by <paramref name="project"/>
        /// (one of DtoMapper's ProjectTo… methods).</summary>
        public Task<PaginatedQuery<TDtoType>> PaginateQuery<TSourceType, TDtoType>(
            Func<IQueryable<TSourceType>, IQueryable<TDtoType>> project, int offset = 0, int limit = 10)
            where TSourceType : BaseTable
            where TDtoType : class;

        public Task<PaginatedQuery<TDtoType>> PaginateQuery<TSourceType, TDtoType>(
            Func<DbSet<TSourceType>, IQueryable<TSourceType>> sourceQuery,
            Func<IQueryable<TSourceType>, IQueryable<TDtoType>> project, int offset = 0, int limit = 10)
            where TSourceType : BaseTable
            where TDtoType : class;
    }

    public class PaginationService : IPaginationService
    {
        private readonly CoralDbContext _context;

        public PaginationService(CoralDbContext context)
        {
            _context = context;
        }

        public async Task<PaginatedQuery<TDtoType>> PaginateQuery<TSourceType, TDtoType>(
            Func<DbSet<TSourceType>, IQueryable<TSourceType>> sourceQuery,
            Func<IQueryable<TSourceType>, IQueryable<TDtoType>> project, int offset = 0, int limit = 10)
            where TSourceType : BaseTable
            where TDtoType : class
        {
            return await PaginateQueryable(sourceQuery(_context.Set<TSourceType>()), project, offset, limit);
        }

        public async Task<PaginatedQuery<TDtoType>> PaginateQuery<TSourceType, TDtoType>(
            Func<IQueryable<TSourceType>, IQueryable<TDtoType>> project, int offset = 0, int limit = 10)
            where TSourceType : BaseTable
            where TDtoType : class
        {
            return await PaginateQueryable(_context.Set<TSourceType>(), project, offset, limit);
        }

        private async Task<PaginatedQuery<TDtoType>> PaginateQueryable<TSourceType, TDtoType>(IQueryable<TSourceType> queryable,
            Func<IQueryable<TSourceType>, IQueryable<TDtoType>> project, int offset, int limit)
            where TSourceType : BaseTable
            where TDtoType : class
        {
            var totalItemCount = await queryable.CountAsync();
            var query = queryable
                .OrderByDescending(i => i.Id)
                .Skip(offset)
                .Take(limit);
            var availableRecords = Math.Max(0, totalItemCount - (offset + limit));
            var querySize = await query.CountAsync();
            var data = await project(query).ToListAsync();

            return new PaginatedQuery<TDtoType>()
            {
                AvailableRecords = availableRecords,
                ResultCount = querySize,
                TotalRecords = totalItemCount,
                Data = data
            };
        } 
    }
}
