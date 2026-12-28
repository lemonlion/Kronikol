// The issue's bool?: what a component written against today's interface reads as, once the member is nullable.
using System;
Console.WriteLine($"today,  a component that says true reads: {((ITodays)new Mine()).HasHttpContextAccessor}");
Console.WriteLine($"bool?,  the same source reads:            {((INullable)new Mine()).HasHttpContextAccessor?.ToString() ?? "null, 'does not apply'"}");
interface ITodays { bool HasHttpContextAccessor => false; }
interface INullable { bool? HasHttpContextAccessor => null; }
class Mine : ITodays, INullable { public bool HasHttpContextAccessor => true; }
