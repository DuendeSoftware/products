// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

namespace Duende.IdentityServer.DataExtensions;

/// <summary>
///     Represents a scalar (primitive) attribute type.
/// </summary>
public sealed record ScalarAttributeType : AttributeType
{
    private ScalarDataType _dataType;
    private AttributeCasing _casing;

    /// <summary>
    ///     Creates a scalar attribute type with the specified data type.
    /// </summary>
    /// <param name="DataType">The scalar data type.</param>
    /// <param name="Casing">
    ///     Whether string values of this attribute are compared case-sensitively. Only
    ///     <see cref="AttributeCasing.Sensitive"/> is valid when <paramref name="DataType"/> is
    ///     <see cref="ScalarDataType.String"/>; throws otherwise.
    /// </param>
    /// <remarks>
    ///     Changing <c>Casing</c> on an attribute that already has stored values is allowed, the same as
    ///     changing the attribute's data type: existing values are not rewritten, and must be saved again
    ///     (for example by re-saving the record that holds them) before they are found again under the new casing.
    ///     The <see cref="DataType"/>/<see cref="Casing"/> invariant (case-sensitive only valid on
    ///     <see cref="ScalarDataType.String"/>) is enforced in both property accessors, so it also holds for a
    ///     <c>with</c> expression that changes either property on an existing instance.
    /// </remarks>
    public ScalarAttributeType(ScalarDataType DataType, AttributeCasing Casing = AttributeCasing.Insensitive)
    {
        this.DataType = DataType;
        this.Casing = Casing;
    }

    /// <summary>
    ///     Gets the scalar data type for this attribute.
    /// </summary>
    public ScalarDataType DataType
    {
        get => _dataType;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentException($"Invalid ScalarDataType value: {value}.", nameof(value));
            }

            if (_casing == AttributeCasing.Sensitive && value != ScalarDataType.String)
            {
                throw new ArgumentException(
                    $"{nameof(DataType)} can only be changed to a type other than {nameof(ScalarDataType)}.{nameof(ScalarDataType.String)} when {nameof(Casing)} is {nameof(AttributeCasing)}.{nameof(AttributeCasing.Insensitive)}.",
                    nameof(value));
            }

            _dataType = value;
        }
    }

    /// <summary>
    ///     Gets whether string values of this attribute are compared case-sensitively. Only ever
    ///     <see cref="AttributeCasing.Sensitive"/> when <see cref="DataType"/> is
    ///     <see cref="ScalarDataType.String"/>.
    /// </summary>
    public AttributeCasing Casing
    {
        get => _casing;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentException($"Invalid AttributeCasing value: {value}.", nameof(value));
            }

            if (value == AttributeCasing.Sensitive && _dataType != ScalarDataType.String)
            {
                throw new ArgumentException(
                    $"{nameof(Casing)} can only be {nameof(AttributeCasing)}.{nameof(AttributeCasing.Sensitive)} when {nameof(DataType)} is {nameof(ScalarDataType)}.{nameof(ScalarDataType.String)}, but the data type is {_dataType}.",
                    nameof(value));
            }

            _casing = value;
        }
    }
}
