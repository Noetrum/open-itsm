using System.Linq.Expressions;

namespace Noetrum.Persistence;

/// <summary>Puts an expression in the place of a lambda's parameter, to build one query expression out of two.</summary>
internal sealed class Replace(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : base.VisitParameter(node);
}
