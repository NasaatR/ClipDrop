using System;
using System.Linq.Expressions;
using System.Reflection;

namespace ClipDrop.Core;

// Trusted code expressions only, never imported JSON. Uses the same canonical
// defaults as a fresh installation, including derived bool/string choices.
public static class SettingDefaults
{
    public static T Value<T>(Expression<Func<T>> read) =>
        Expression.Lambda<Func<T>>(new DefaultsVisitor().Visit(read.Body)!).Compile()();
    private sealed class DefaultsVisitor : ExpressionVisitor
    {
        private readonly ShelfSettings _defaults = new();
        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Member is PropertyInfo property && property.DeclaringType is { } type && type.IsAssignableFrom(typeof(ShelfSettings)))
                return Expression.Constant(property.GetValue(_defaults), node.Type);
            return base.VisitMember(node);
        }
    }
}
