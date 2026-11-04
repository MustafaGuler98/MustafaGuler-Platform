using Microsoft.Extensions.Logging;
using MustafaGuler.Core.DTOs.Events;
using MustafaGuler.Core.Entities;
using MustafaGuler.Core.Interfaces;

namespace MustafaGuler.Service.Services
{
    // Used when Kafka is disabled; sends contact emails directly via SMTP and updates IsMailSent.
    public class DirectEmailQueueService : IEmailQueueService
    {
        private readonly IMailService _mailService;
        private readonly IGenericRepository<ContactMessage> _contactRepository;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<DirectEmailQueueService> _logger;

        public DirectEmailQueueService(
            IMailService mailService,
            IGenericRepository<ContactMessage> contactRepository,
            IUnitOfWork unitOfWork,
            ILogger<DirectEmailQueueService> logger)
        {
            _mailService = mailService;
            _contactRepository = contactRepository;
            _unitOfWork = unitOfWork;
            _logger = logger;
        }

        public async Task QueueEmailAsync(EmailEvent emailEvent)
        {
            var contactMessage = await _contactRepository.GetByIdAsync(emailEvent.ContactMessageId);
            if (contactMessage == null)
            {
                _logger.LogWarning("ContactMessage not found for direct email delivery: {ContactMessageId}", emailEvent.ContactMessageId);
                return;
            }

            var mailSent = await _mailService.SendContactEmailAsync(contactMessage);
            if (mailSent)
            {
                contactMessage.IsMailSent = true;
                _contactRepository.Update(contactMessage);
                await _unitOfWork.CommitAsync();
            }
        }
    }
}
