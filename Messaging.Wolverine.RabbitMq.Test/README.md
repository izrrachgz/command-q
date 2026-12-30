# CommandQ.Messaging.Wolverine.RabbitMQ tests

This project verifies Wolverine option mapping, cancellation, envelope metadata, explicit handler registration, worker validation and dependency
boundaries. The standard tests use local proxies and configuration objects. Set `COMMANDQ_TEST_RABBITMQ` to a disposable broker connection with topology provisioning enabled for the integration fixture. The live regression creates two ordered queues bound to the same fanout exchange and verifies that each invokes its own handler exactly once for the test event.

```powershell
.\scripts\test.ps1 -Project Messaging.Wolverine.RabbitMq.Test/Messaging.Wolverine.RabbitMq.Test.csproj -Filter '*RabbitMqOrderedListenerIntegrationTest*'
```
