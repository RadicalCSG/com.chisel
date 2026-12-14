namespace Chisel.Core
{
	// This field and the field named by other are shown on one row, as its X and Z: always, or while the bool field named
	// by condition is on, otherwise this field alone. The other field is HideInInspector, so it isn't shown twice.
	public class ConditionalPairAttribute : ConditionalBaseAttribute
	{
		public readonly string    Other;
		public readonly Condition Condition;

		public ConditionalPairAttribute(string other, string condition = null)
		{
			Other     = other;
			Condition = new Condition(condition);
		}
	}
}
