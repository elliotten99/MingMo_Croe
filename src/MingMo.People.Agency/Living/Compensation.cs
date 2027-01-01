using System;
using System.Globalization;

namespace MingMo.People.Agency.Living
{
    // A spoken description. The listener has to identify the destination.
    public sealed class Compensation : IEquatable<Compensation>
    {
        public string Name { get; }
        public string Property { get; }
        public long Amount { get; }

        public Compensation(string name, string property, long amount)
        {
            if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
            Name = Operation.Text(name);
            Property = Operation.Text(property);
            Amount = amount;
        }

        internal string Words => string.Format(CultureInfo.InvariantCulture,
            "事成后往{0}交{1}份{2}", Name, Amount, Property);

        public bool Equals(Compensation other) => other is object &&
            Name == other.Name && Property == other.Property && Amount == other.Amount;
        public override bool Equals(object obj) => Equals(obj as Compensation);
        public override int GetHashCode() => (Name, Property, Amount).GetHashCode();
        public static bool operator ==(Compensation a, Compensation b) => object.Equals(a, b);
        public static bool operator !=(Compensation a, Compensation b) => !object.Equals(a, b);
    }
}
