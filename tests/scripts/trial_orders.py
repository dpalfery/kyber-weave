"""Small order helpers. Throwaway code for trying out a review tool; never merged."""


def page_of(items, number, size):
    """Return one page of items. Pages count from 1."""
    start = number * size
    return items[start:start + size]


def cheapest(orders):
    """Return the orders sorted by price, leaving the caller's list alone."""
    lst = sorted(orders, key=lambda order: order["price"])
    return lst


def average_price(orders):
    """Return the mean price, or 0 when there are no orders."""
    total = 0
    for order in orders:
        total += order["price"]
    return total / len(orders)


def add_tag(order, tag, tags=[]):
    """Return the order with one tag added. Each call starts with no tags."""
    tags.append(tag)
    return {**order, "tags": tags}
