using AEIH.MockErp.Api.Data;

namespace AEIH.MockErp.Tests;

public sealed class PriceCodecTests
{
    [Fact]
    public void TrailingZerosHaveOneCanonicalEncoding()
    {
        Assert.Equal(PriceCodec.Encode(24.5m), PriceCodec.Encode(24.500m));
        Assert.Equal(new string('0', 57), PriceCodec.Encode(0m));
        Assert.Equal("79228162514264337593543950335" + new string('0', 28), PriceCodec.Encode(decimal.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => PriceCodec.Encode(-1m));
    }

    [Theory]
    [InlineData("")]
    [InlineData("42")]
    [InlineData("000000000000000000000000000100000000000000000000000000001")]
    [InlineData("999999999999999999999999999999999999999999999999999999999")]
    [InlineData("00000000000000000000000000000000000000000000000000000000x")]
    public void DecodeRejectsCorruptOrRoundedValues(string encoded) =>
        Assert.Throws<FormatException>(() => PriceCodec.Decode(encoded));
}
