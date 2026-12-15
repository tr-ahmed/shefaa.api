using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shefaa.Domain.Messaging;

namespace Shefaa.Infrastructure.Persistence.Configurations;

public class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("ChatMessages");
        builder.HasKey(m => m.Id);
        builder.ApplySoftDeleteFilter();

        builder.Property(m => m.SenderUserId).IsRequired().HasMaxLength(100);
        builder.Property(m => m.SenderName).IsRequired().HasMaxLength(200);
        builder.Property(m => m.SenderRole).IsRequired().HasMaxLength(50);
        builder.Property(m => m.ReceiverUserId).IsRequired().HasMaxLength(100);
        builder.Property(m => m.Content).IsRequired().HasMaxLength(4000);

        builder.HasOne(m => m.Appointment)
            .WithMany()
            .HasForeignKey(m => m.AppointmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(m => new { m.AppointmentId, m.CreatedAt });
        builder.HasIndex(m => new { m.ReceiverUserId, m.IsRead });
    }
}
