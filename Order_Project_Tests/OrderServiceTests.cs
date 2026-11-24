using Moq;
using Order_Project.Models;
using Order_Project.Services;
using Order_Project.Services.Intefraces;

namespace Order_Project_Tests
{
    /// <summary>
    /// Юніт-тести бізнес-логіки <see cref="OrderService"/>.
    /// Залежності (склад, оплата, сповіщення) замінено mock-об'єктами Moq.
    /// </summary>
    public class OrderServiceTests
    {
        private readonly Mock<IInventoryService> _inventoryMock;
        private readonly Mock<IPaymentService> _paymentMock;
        private readonly Mock<INotificationService> _notificationMock;
        private readonly OrderService _service;

        public OrderServiceTests()
        {
            _inventoryMock = new Mock<IInventoryService>();
            _paymentMock = new Mock<IPaymentService>();
            _notificationMock = new Mock<INotificationService>();

            _service = new OrderService(_inventoryMock.Object, _paymentMock.Object, _notificationMock.Object);
        }

        /// <summary>
        /// Налаштовує "успішний" сценарій: товар є на складі, оплата проходить.
        /// </summary>
        private void SetupSuccessfulFlow()
        {
            _inventoryMock.Setup(i => i.CheckStock(It.IsAny<string>(), It.IsAny<int>())).Returns(true);
            _paymentMock.Setup(p => p.ProcessPayment(It.IsAny<Order>())).Returns(true);
        }

        // ---------------------------------------------------------------
        // CreateOrder
        // ---------------------------------------------------------------

        /// <summary>
        /// Створення замовлення з коректними даними повертає не-null оплачене замовлення
        /// з правильним товаром, кількістю та Id = 1.
        /// Перевірки: Assert.NotNull, Assert.Equal, Assert.True.
        /// </summary>
        [Fact]
        public void CreateOrder_ValidData_ReturnsPaidOrderWithCorrectFields()
        {
            SetupSuccessfulFlow();

            var order = _service.CreateOrder("Laptop", 2);

            Assert.NotNull(order);
            Assert.Equal(1, order.Id);
            Assert.Equal("Laptop", order.Product);
            Assert.Equal(2, order.Quantity);
            Assert.True(order.IsPaid);
        }

        /// <summary>
        /// Порожня або null назва товару спричиняє ArgumentException,
        /// а до складу сервіс навіть не звертається.
        /// Перевірки: [Theory]/[InlineData], Assert.Throws, Assert.Equal, Verify(..., Times.Never), It.IsAny.
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void CreateOrder_EmptyProductName_ThrowsArgumentException(string? product)
        {
            var ex = Assert.Throws<ArgumentException>(() => _service.CreateOrder(product!, 1));

            Assert.Equal("Product name required.", ex.Message);
            _inventoryMock.Verify(i => i.CheckStock(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }

        /// <summary>
        /// Нульова або від'ємна кількість спричиняє ArgumentException для різних наборів даних.
        /// Перевірки: [Theory]/[InlineData], Assert.Throws, Assert.Equal.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-100)]
        public void CreateOrder_NonPositiveQuantity_ThrowsArgumentException(int quantity)
        {
            var ex = Assert.Throws<ArgumentException>(() => _service.CreateOrder("Laptop", quantity));

            Assert.Equal("Quantity must be positive.", ex.Message);
        }

        /// <summary>
        /// Якщо товару недостатньо на складі, викидається InvalidOperationException,
        /// товар не списується, а оплата не виконується.
        /// Перевірки: Assert.Throws, Assert.Equal, Verify(..., Times.Never), It.IsAny.
        /// </summary>
        [Fact]
        public void CreateOrder_NotEnoughStock_ThrowsAndDoesNotReduceStockOrCharge()
        {
            _inventoryMock.Setup(i => i.CheckStock("Laptop", 10)).Returns(false);

            var ex = Assert.Throws<InvalidOperationException>(() => _service.CreateOrder("Laptop", 10));

            Assert.Equal("Not enough stock.", ex.Message);
            _inventoryMock.Verify(i => i.ReduceStock(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
            _paymentMock.Verify(p => p.ProcessPayment(It.IsAny<Order>()), Times.Never);
        }

        /// <summary>
        /// При успішному створенні замовлення товар списується зі складу рівно один раз
        /// саме з тими назвою та кількістю, що передані в метод.
        /// Перевірки: Verify(..., Times.Once).
        /// </summary>
        [Fact]
        public void CreateOrder_ValidData_ReducesStockOnce()
        {
            SetupSuccessfulFlow();

            _service.CreateOrder("Phone", 3);

            _inventoryMock.Verify(i => i.ReduceStock("Phone", 3), Times.Once);
        }

        /// <summary>
        /// Після успішної оплати клієнту надсилається підтвердження
        /// саме для створеного оплаченого замовлення.
        /// Перевірки: Verify(), It.Is(predicate).
        /// </summary>
        [Fact]
        public void CreateOrder_PaymentSucceeded_SendsConfirmationForPaidOrder()
        {
            SetupSuccessfulFlow();

            _service.CreateOrder("Tablet", 1);

            _notificationMock.Verify(n => n.SendConfirmation(
                It.Is<Order>(o => o.Product == "Tablet" && o.Quantity == 1 && o.IsPaid)));
        }

        /// <summary>
        /// Якщо оплата не пройшла: товар повертається на склад, підтвердження не надсилається,
        /// викидається InvalidOperationException, а список замовлень лишається порожнім.
        /// Перевірки: Assert.Throws, Assert.Equal, Verify(..., Times.Once), Verify(..., Times.Never), It.IsAny, Assert.Empty.
        /// </summary>
        [Fact]
        public void CreateOrder_PaymentFailed_ReturnsStockAndThrows()
        {
            _inventoryMock.Setup(i => i.CheckStock("Laptop", 2)).Returns(true);
            _paymentMock.Setup(p => p.ProcessPayment(It.IsAny<Order>())).Returns(false);

            var ex = Assert.Throws<InvalidOperationException>(() => _service.CreateOrder("Laptop", 2));

            Assert.Equal("Payment failed.", ex.Message);
            _inventoryMock.Verify(i => i.IncreaseStock("Laptop", 2), Times.Once);
            _notificationMock.Verify(n => n.SendConfirmation(It.IsAny<Order>()), Times.Never);
            Assert.Empty(_service.GetOrders());
        }

        /// <summary>
        /// Два послідовно створені замовлення отримують різні ідентифікатори (без дублікатів Id).
        /// Перевірки: Assert.NotEqual.
        /// </summary>
        [Fact]
        public void CreateOrder_TwoOrders_HaveDifferentIds()
        {
            SetupSuccessfulFlow();

            var first = _service.CreateOrder("Laptop", 1);
            var second = _service.CreateOrder("Mouse", 5);

            Assert.NotEqual(first.Id, second.Id);
        }

        /// <summary>
        /// Для трьох успішних замовлень підтвердження надсилається рівно тричі.
        /// Перевірки: Verify(..., Times.Exactly(n)), It.IsAny.
        /// </summary>
        [Fact]
        public void CreateOrder_ThreeOrders_SendsConfirmationExactlyThreeTimes()
        {
            SetupSuccessfulFlow();

            _service.CreateOrder("Laptop", 1);
            _service.CreateOrder("Mouse", 2);
            _service.CreateOrder("Keyboard", 3);

            _notificationMock.Verify(n => n.SendConfirmation(It.IsAny<Order>()), Times.Exactly(3));
        }

        /// <summary>
        /// Під час створення одного замовлення наявність товару перевіряється хоча б раз,
        /// а оплата проводиться не більше одного разу (без подвійного списання коштів).
        /// Перевірки: Verify(..., Times.AtLeastOnce), Verify(..., Times.AtMost(n)), It.IsAny.
        /// </summary>
        [Fact]
        public void CreateOrder_ValidData_ChecksStockAtLeastOnceAndChargesAtMostOnce()
        {
            SetupSuccessfulFlow();

            _service.CreateOrder("Monitor", 1);

            _inventoryMock.Verify(i => i.CheckStock("Monitor", 1), Times.AtLeastOnce);
            _paymentMock.Verify(p => p.ProcessPayment(It.IsAny<Order>()), Times.AtMost(1));
        }

        // ---------------------------------------------------------------
        // GetOrders
        // ---------------------------------------------------------------

        /// <summary>
        /// Для нового сервісу список замовлень існує (не null) і порожній.
        /// Перевірки: Assert.NotNull, Assert.Empty.
        /// </summary>
        [Fact]
        public void GetOrders_NoOrdersCreated_ReturnsEmptyList()
        {
            var orders = _service.GetOrders();

            Assert.NotNull(orders);
            Assert.Empty(orders);
        }

        /// <summary>
        /// Після успішного створення замовлення список не порожній і містить саме це замовлення.
        /// Перевірки: Assert.NotEmpty, Assert.Contains.
        /// </summary>
        [Fact]
        public void GetOrders_AfterSuccessfulCreate_ContainsCreatedOrder()
        {
            SetupSuccessfulFlow();

            var order = _service.CreateOrder("Headphones", 2);
            var orders = _service.GetOrders();

            Assert.NotEmpty(orders);
            Assert.Contains(order, orders);
        }

        // ---------------------------------------------------------------
        // UpdateOrder
        // ---------------------------------------------------------------

        /// <summary>
        /// Оновлення наявного замовлення з коректною кількістю повертає true
        /// і змінює кількість у збереженому замовленні.
        /// Перевірки: Assert.True, Assert.Equal.
        /// </summary>
        [Fact]
        public void UpdateOrder_ExistingOrderValidQuantity_ReturnsTrueAndUpdatesQuantity()
        {
            SetupSuccessfulFlow();
            var order = _service.CreateOrder("Laptop", 1);

            var result = _service.UpdateOrder(order.Id, 5);

            Assert.True(result);
            Assert.Equal(5, _service.GetOrders().Single(o => o.Id == order.Id).Quantity);
        }

        /// <summary>
        /// Оновлення наявного замовлення некоректною кількістю (0 або від'ємна) повертає false,
        /// а початкова кількість не змінюється.
        /// Перевірки: [Theory]/[InlineData], Assert.False, Assert.Equal.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void UpdateOrder_InvalidQuantity_ReturnsFalseAndKeepsQuantity(int newQuantity)
        {
            SetupSuccessfulFlow();
            var order = _service.CreateOrder("Laptop", 2);

            var result = _service.UpdateOrder(order.Id, newQuantity);

            Assert.False(result);
            Assert.Equal(2, order.Quantity);
        }

        /// <summary>
        /// Спроба оновити неіснуюче замовлення повертає false.
        /// Перевірки: Assert.False, Assert.Null.
        /// </summary>
        [Fact]
        public void UpdateOrder_NonExistingOrder_ReturnsFalse()
        {
            var result = _service.UpdateOrder(42, 3);

            Assert.False(result);
            Assert.Null(_service.GetOrders().Find(o => o.Id == 42));
        }

        // ---------------------------------------------------------------
        // RemoveOrder
        // ---------------------------------------------------------------

        /// <summary>
        /// Видалення наявного замовлення повертає true, повертає товар на склад
        /// і прибирає замовлення зі списку.
        /// Перевірки: Assert.True, Verify(..., Times.Once), Assert.Null, Assert.Empty.
        /// </summary>
        [Fact]
        public void RemoveOrder_ExistingOrder_ReturnsTrueAndReturnsStock()
        {
            SetupSuccessfulFlow();
            var order = _service.CreateOrder("Camera", 4);

            var result = _service.RemoveOrder(order.Id);

            Assert.True(result);
            _inventoryMock.Verify(i => i.IncreaseStock("Camera", 4), Times.Once);
            Assert.Null(_service.GetOrders().Find(o => o.Id == order.Id));
            Assert.Empty(_service.GetOrders());
        }

        /// <summary>
        /// Видалення неіснуючого замовлення повертає false і не змінює склад.
        /// Перевірки: Assert.False, Verify(..., Times.Never), It.IsAny.
        /// </summary>
        [Fact]
        public void RemoveOrder_NonExistingOrder_ReturnsFalseAndDoesNotTouchStock()
        {
            var result = _service.RemoveOrder(99);

            Assert.False(result);
            _inventoryMock.Verify(i => i.IncreaseStock(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        }
    }
}
