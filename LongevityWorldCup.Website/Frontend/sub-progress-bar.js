let previousSubProgressStage = 0;

// Function to update sub progress bar based on the current sub-stage
function updateSubProgress(currentSubStage) {
    const subProgressFill = document.getElementById('subProgressFill');
    const subStages = document.querySelectorAll('.sub-progress-container .stage');
    const subProgressContainerItem = document.getElementById('subProgressContainerItem');

    // The marker hops the way you moved, so stepping back reads as going back.
    if (subProgressContainerItem && previousSubProgressStage && currentSubStage !== previousSubProgressStage) {
        subProgressContainerItem.dataset.direction = currentSubStage < previousSubProgressStage ? 'back' : 'forward';
    }
    previousSubProgressStage = currentSubStage;

    // Update sub-progress stages
    subStages.forEach((s, index) => {
        if (index < currentSubStage - 1) {
            s.className = 'stage completed';
        } else if (index === currentSubStage - 1) {
            s.className = 'stage active';
        } else {
            s.className = 'stage';
        }
        if (index === currentSubStage - 1) s.setAttribute('aria-current', 'step');
        else s.removeAttribute('aria-current');
    });

    // Update sub-progress bar fill
    const subProgressPercentage = Math.min(100, ((currentSubStage - 1) / (subStages.length - 1)) * 100);
    subProgressFill.style.width = `${subProgressPercentage}%`;

    syncStickyKit(subStages);

    // The journey's current station fills its halo with the same steps.
    if (typeof setMainProgressStationProgress === 'function' && subStages.length > 0) {
        setMainProgressStationProgress(Math.min(currentSubStage, subStages.length) / subStages.length);
    }

    if (currentSubStage == 99) {
        subProgressContainerItem.style.display = 'none';
    }
    else {
        subProgressContainerItem.style.display = 'block';
    }
}

// While the meter is scrolled away, the sticky progress row keeps the camera and
// lab stops beside the station name, lit the same way as on the meter.
function syncStickyKit(subStages) {
    const row = document.getElementById('site-sticky-progress');
    if (!row) return;
    let kit = row.querySelector('.sticky-kit');
    subStages.forEach(stage => {
        const icon = stage.querySelector('.sub-progress-kit > i');
        if (!icon) return;
        if (!kit) {
            kit = document.createElement('span');
            kit.className = 'sticky-kit';
            kit.setAttribute('aria-hidden', 'true');
            row.appendChild(kit);
        }
        let stop = kit.querySelector(`[data-kit="${stage.dataset.kit}"]`);
        if (!stop) {
            stop = document.createElement('span');
            stop.className = 'sticky-kit-stop';
            stop.dataset.kit = stage.dataset.kit;
            stop.appendChild(icon.cloneNode());
            kit.appendChild(stop);
        }
        stop.classList.toggle('active', stage.classList.contains('active'));
        stop.classList.toggle('completed', stage.classList.contains('completed'));
    });
}

// Example usage:
// updateSubProgress(3);
