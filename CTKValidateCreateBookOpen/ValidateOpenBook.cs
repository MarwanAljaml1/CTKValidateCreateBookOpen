using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;

namespace CTKValidateCreateBookOpen
{
    public class ValidateOpenBook : IPlugin
    {
        // Values from your global choice (Booking System Status / Field Service Status)
        private enum FieldServiceStatus
        {
            Scheduled = 690970000,
            Traveling = 690970001,
            OnBreak = 690970002,
            InProgress = 690970003,
            Completed = 690970004,
            Canceled = 690970005
        }

        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var tracing = (ITracingService)serviceProvider.GetService(typeof(ITracingService));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var service = factory.CreateOrganizationService(context.UserId);

            try
            {
                // Run only on Create of Bookable Resource Booking
                if (!string.Equals(context.MessageName, "Create", StringComparison.OrdinalIgnoreCase))
                    return;

                if (!string.Equals(context.PrimaryEntityName, "bookableresourcebooking", StringComparison.OrdinalIgnoreCase))
                    return;

                if (!context.InputParameters.Contains("Target") || !(context.InputParameters["Target"] is Entity target))
                    return;

                // Must have Work Order
                var workOrderRef = target.GetAttributeValue<EntityReference>("msdyn_workorder");
                if (workOrderRef == null)
                    return;

                // Find existing ACTIVE bookings for the same WO
                // where Booking Status -> Field Service Status is one of:
                // Scheduled, Traveling, On Break, In Progress
                var qe = new QueryExpression("bookableresourcebooking")
                {
                    ColumnSet = new ColumnSet("bookableresourcebookingid"),
                    TopCount = 1
                };

                qe.Criteria.AddCondition("msdyn_workorder", ConditionOperator.Equal, workOrderRef.Id);
                qe.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0); // Active
                qe.Criteria.AddCondition("bookingstatus", ConditionOperator.NotNull); // must have status

                // ✅ Join to bookingstatus table
                var linkStatus = qe.AddLink(
                    "bookingstatus",          // target entity
                    "bookingstatus",          // from: lookup field on booking (EntityReference)
                    "bookingstatusid",        // to: primary key on bookingstatus
                    JoinOperator.Inner);

                // ✅ Filter on bookingstatus.msdyn_fieldservicestatus
                linkStatus.LinkCriteria.AddCondition(
                    "msdyn_fieldservicestatus",
                    ConditionOperator.In,
                    new object[]
                    {
                        (int)FieldServiceStatus.Scheduled,
                        (int)FieldServiceStatus.Traveling,
                        (int)FieldServiceStatus.OnBreak,
                        (int)FieldServiceStatus.InProgress
                    });

                var existing = service.RetrieveMultiple(qe);

                if (existing.Entities.Count > 0)
                {
                    throw new InvalidPluginExecutionException(
                        "You cannot create a new booking because another booking is already open for this Work Order."
                    );
                }
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
            }
            catch (Exception ex)
            {
                tracing.Trace("ValidateOpenBook Error: {0}", ex.ToString());
                throw new InvalidPluginExecutionException("Booking validation failed. " + ex.Message);
            }
        }
    }
}