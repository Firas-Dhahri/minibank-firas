using MiniBank.Transfers.Domain;
using Xunit;

namespace MiniBank.Transfers.Tests;

public sealed class TransferFeeCalculatorTests
{
    [Fact]
    public void Compute_SameCurrency_ReturnsFixedFee()
    {
        var fee = TransferFeeCalculator.Compute(425m, crossCurrency: false);

        Assert.Equal(0.50m, fee);
    }

    [Fact]
    public void Compute_CrossCurrencyBelowMinimum_ReturnsMinimumFee()
    {
        var fee = TransferFeeCalculator.Compute(100m, crossCurrency: true);

        Assert.Equal(2.00m, fee);
    }

    [Fact]
    public void Compute_CrossCurrencyHalfCent_RoundsUp()
    {
        var fee = TransferFeeCalculator.Compute(425m, crossCurrency: true);

        Assert.Equal(2.13m, fee);
    }
}
