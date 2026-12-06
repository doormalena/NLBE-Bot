namespace NLBE_Bot.Configuration;

using System;
using System.ComponentModel.DataAnnotations;

/// <summary>
/// Requires a Discord snowflake ID to be configured. <see cref="RequiredAttribute"/> cannot be used for this, because a
/// missing <see cref="ulong"/> value binds to 0 and therefore always passes validation.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class RequiredIdAttribute : RangeAttribute
{
	public RequiredIdAttribute() : base(typeof(ulong), "1", "18446744073709551615") // ulong.MaxValue, must be a constant.
	{
		ErrorMessage = "The {0} field must be configured with a valid Discord ID.";
	}
}
